namespace Shared.Authentication;

using Shared.Enums;

public sealed record StartDeviceLoginRequest(string Email);

public sealed record StartDeviceLoginResponse(
    string DeviceCode,
    string UserCode,
    DateTimeOffset ExpiresAt,
    int PollIntervalSeconds);

public sealed record ApproveDeviceLoginRequest(string UserCode);

public sealed record PollDeviceLoginRequest(string DeviceCode);

public sealed record PollDeviceLoginResponse(DeviceLoginStatus Status, string? Token = null, DateTimeOffset? ExpiresAt = null);
