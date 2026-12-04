using System.Text.Encodings.Web;
using System.Threading.Channels;
using MailKit;
using MailKit.Security;
using Microsoft.Extensions.Options;
using MimeKit;

namespace MDMS.API.Services;

public interface IEmailSender
{
    ValueTask EnqueuePasswordResetAsync(string email, string resetUrl, CancellationToken cancellationToken);
}

public sealed class PasswordResetEmailQueue : IEmailSender
{
    private readonly Channel<PasswordResetEmail> _channel = Channel.CreateUnbounded<PasswordResetEmail>(
        new UnboundedChannelOptions { SingleReader = true, SingleWriter = false });

    public ValueTask EnqueuePasswordResetAsync(
        string email,
        string resetUrl,
        CancellationToken cancellationToken) =>
        _channel.Writer.WriteAsync(new PasswordResetEmail(email, resetUrl), cancellationToken);

    public IAsyncEnumerable<PasswordResetEmail> ReadAllAsync(CancellationToken cancellationToken) =>
        _channel.Reader.ReadAllAsync(cancellationToken);
}

public sealed record PasswordResetEmail(string Recipient, string ResetUrl);

public sealed class SmtpEmailSender(IOptions<SmtpEmailOptions> options)
{
    private readonly SmtpEmailOptions _options = options.Value;

    public async Task SendPasswordResetAsync(
        PasswordResetEmail email,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(_options.Host)
            || _options.Port is < 1 or > 65535
            || string.IsNullOrWhiteSpace(_options.FromEmail)
            || string.IsNullOrWhiteSpace(_options.FromName))
        {
            throw new InvalidOperationException(
                "Configure Smtp:Host, Smtp:Port, Smtp:FromEmail, and Smtp:FromName before sending password reset emails.");
        }

        if (!string.IsNullOrWhiteSpace(_options.Username) && string.IsNullOrWhiteSpace(_options.Password))
        {
            throw new InvalidOperationException("Configure Smtp:Password when Smtp:Username is set.");
        }

        var message = new MimeMessage();
        message.From.Add(new MailboxAddress(_options.FromName, _options.FromEmail));
        message.To.Add(MailboxAddress.Parse(email.Recipient));
        message.Subject = "Reset your Meterwise password";
        var encodedUrl = HtmlEncoder.Default.Encode(email.ResetUrl);
        message.Body = new BodyBuilder
        {
            TextBody = $"Use this link within 30 minutes to reset your password:\n{email.ResetUrl}\n\nIf you did not request this, you can ignore this email.",
            HtmlBody = $"<p>Use this link within 30 minutes to reset your password:</p><p><a href=\"{encodedUrl}\">Reset your password</a></p><p>If you did not request this, you can ignore this email.</p>"
        }.ToMessageBody();

        using var client = new MailKit.Net.Smtp.SmtpClient();
        var secureSocketOptions = _options.UseSsl
            ? SecureSocketOptions.SslOnConnect
            : SecureSocketOptions.StartTlsWhenAvailable;
        await client.ConnectAsync(_options.Host, _options.Port, secureSocketOptions, cancellationToken);
        if (!string.IsNullOrWhiteSpace(_options.Username))
        {
            await client.AuthenticateAsync(_options.Username, _options.Password, cancellationToken);
        }

        await client.SendAsync(message, cancellationToken);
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
                await emailSender.SendPasswordResetAsync(email, stoppingToken);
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
                logger.LogError(exception, "Password reset email delivery failed.");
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
