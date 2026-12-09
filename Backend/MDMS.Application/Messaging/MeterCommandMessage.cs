namespace MDMS.Application.Messaging;

public sealed record MeterCommandMessage(Guid CommandId, Guid MeterId, string Command);
