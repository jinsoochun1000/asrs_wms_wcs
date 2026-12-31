namespace AsrsDemo.Contracts.Cranes;

/// <param name="RejectReason">거부된 경우의 사유. 수락이면 null.</param>
public sealed record ModeChangeResult(bool Accepted, string? RejectReason);
