using System.Text.Encodings.Web;
using System.Threading.Channels;
using MailKit.Security;
using Microsoft.Extensions.Options;
using MimeKit;

namespace MDMS.API.Services;

public interface IEmailSender
{
    ValueTask EnqueuePasswordResetAsync(string email, string resetUrl, CancellationToken cancellationToken);
    ValueTask EnqueueAccountSetupAsync(string email, string fullName, string setupUrl, CancellationToken cancellationToken);
}

public sealed class PasswordResetEmailQueue : IEmailSender
{
    private readonly Channel<QueuedEmailMessage> _channel = Channel.CreateUnbounded<QueuedEmailMessage>(
        new UnboundedChannelOptions { SingleReader = true, SingleWriter = false });

    public ValueTask EnqueuePasswordResetAsync(
        string email,
        string resetUrl,
        CancellationToken cancellationToken) =>
        _channel.Writer.WriteAsync(
            new QueuedEmailMessage(EmailKind.PasswordReset, email, "", resetUrl),
            cancellationToken);

    public ValueTask EnqueueAccountSetupAsync(
        string email,
        string fullName,
        string setupUrl,
        CancellationToken cancellationToken) =>
        _channel.Writer.WriteAsync(
            new QueuedEmailMessage(EmailKind.AccountSetup, email, fullName, setupUrl),
            cancellationToken);

    public IAsyncEnumerable<QueuedEmailMessage> ReadAllAsync(CancellationToken cancellationToken) =>
        _channel.Reader.ReadAllAsync(cancellationToken);
}

public enum EmailKind
{
    PasswordReset,
    AccountSetup
}

public sealed record QueuedEmailMessage(EmailKind Kind, string Recipient, string FullName, string ActionUrl);

public sealed class SmtpEmailSender(IOptions<SmtpEmailOptions> options)
{
    private readonly SmtpEmailOptions _options = options.Value;

    public async Task SendAsync(
        QueuedEmailMessage email,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(_options.Host)
            || _options.Port is < 1 or > 65535
            || string.IsNullOrWhiteSpace(_options.FromEmail)
            || string.IsNullOrWhiteSpace(_options.FromName))
        {
            throw new InvalidOperationException(
                "Configure Smtp:Host, Smtp:Port, Smtp:FromEmail, and Smtp:FromName before sending emails.");
        }

        if (!string.IsNullOrWhiteSpace(_options.Username) && string.IsNullOrWhiteSpace(_options.Password))
        {
            throw new InvalidOperationException("Configure Smtp:Password when Smtp:Username is set.");
        }

        var message = new MimeMessage();
        message.From.Add(new MailboxAddress(_options.FromName, _options.FromEmail));
        message.To.Add(MailboxAddress.Parse(email.Recipient));
        var encodedUrl = HtmlEncoder.Default.Encode(email.ActionUrl);

        if (email.Kind == EmailKind.AccountSetup)
        {
            var encodedName = HtmlEncoder.Default.Encode(string.IsNullOrWhiteSpace(email.FullName) ? "there" : email.FullName);
            message.Subject = "Set up your Meterwise account";
            message.Body = new BodyBuilder
            {
                TextBody = $"Hello {email.FullName},\n\nAn administrator has created your Meterwise account. Use this link within 48 hours to set your password and activate sign-in:\n{email.ActionUrl}\n",
                HtmlBody = $"<p>Hello {encodedName},</p><p>An administrator has created your Meterwise account. Use this link within 48 hours to set your password and activate sign-in:</p><p><a href=\"{encodedUrl}\">Set up your account</a></p>"
            }.ToMessageBody();
        }
        else
        {
            message.Subject = "Reset your Meterwise password";
            message.Body = new BodyBuilder
            {
                TextBody = $"Use this link within 30 minutes to reset your password:\n{email.ActionUrl}\n\nIf you did not request this, you can ignore this email.",
                HtmlBody = $"<p>Use this link within 30 minutes to reset your password:</p><p><a href=\"{encodedUrl}\">Reset your password</a></p><p>If you did not request this, you can ignore this email.</p>"
            }.ToMessageBody();
        }

        using var client = new MailKit.Net.Smtp.SmtpClient();
        var secureSocketOptions = _options.UseSsl
            ? SecureSocketOptions.SslOnConnect
            : SecureSocketOptions.StartTlsWhenAvailable;
        await client.ConnectAsync(_options.Host, _options.Port, secureSocketOptions, cancellationToken);
        if (!string.IsNullOrWhiteSpace(_options.Username))
        {
            await client.AuthenticateAsync(_options.Username, _options.Password, cancellationToken);
        }

        await MailKit.IMailTransportExtensions.SendAsync(client, message, cancellationToken);
        await client.DisconnectAsync(true, cancellationToken);
    }
}

public sealed class PasswordResetEmailWorker(
    PasswordResetEmailQueue queue,
    SmtpEmailSender emailSender,
    ILogger<PasswordResetEmailWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await foreach (var email in queue.ReadAllAsync(stoppingToken))
        {
            try
            {
                await emailSender.SendAsync(email, stoppingToken);
            }
            catch (Exception exception) when (
                exception is MailKit.CommandException
                or MailKit.ProtocolException
                or MailKit.ServiceNotConnectedException
                or MailKit.ServiceNotAuthenticatedException
                or MimeKit.ParseException
                or IOException
                or System.Net.Sockets.SocketException
                or System.Security.Authentication.AuthenticationException
                or TimeoutException
                or InvalidOperationException)
            {
                logger.LogError(exception, "Email delivery failed for kind {Kind}.", email.Kind);
            }
        }
    }
}

public sealed class SmtpEmailOptions
{
    public const string SectionName = "Smtp";
    public string Host { get; set; } = "";
    public int Port { get; set; } = 587;
    public bool UseSsl { get; set; }
    public string Username { get; set; } = "";
    public string Password { get; set; } = "";
    public string FromEmail { get; set; } = "";
    public string FromName { get; set; } = "Meterwise";
}
