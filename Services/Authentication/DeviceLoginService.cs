using System.Net.Mail;
using Shared.Authentication;
using Shared.Enums;

namespace Services.Authentication;

public sealed class DeviceLoginService(IDeviceLoginRepository repository, TimeProvider clock)
{
    public static readonly TimeSpan SessionLifetime = TimeSpan.FromMinutes(10);
    public static readonly TimeSpan TokenLifetime = TimeSpan.FromHours(4);
    public const int PollIntervalSeconds = 5;

    public async Task<StartDeviceLoginResponse?> StartAsync(string email, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(email) || !MailAddress.TryCreate(email.Trim(), out var address) ||
            !string.Equals(address.Address, email.Trim(), StringComparison.OrdinalIgnoreCase))
        {
            throw new ArgumentException("Enter a valid email address.", nameof(email));
        }

        var user = await repository.FindUserByEmailAsync(address.Address, cancellationToken);

        if (user is null)
        {
            return null;
        }

        for (var attempt = 0; attempt < 10; attempt++)
        {
            var userCode = DeviceLoginSecrets.CreateUserCode();
            var secret = DeviceLoginSecrets.CreateSecret();
            var expiresAt = clock.GetUtcNow().Add(SessionLifetime);
            var session = new DeviceLoginSession
            {
                Id = DeviceLoginSecrets.HashSecret(userCode),
                UserId = user.Id,
                DeviceSecretHash = DeviceLoginSecrets.HashSecret(secret),
                TokenHash = DeviceLoginSecrets.HashSecret(DeviceLoginSecrets.DeriveToken(secret)),
                ExpiresAt = expiresAt,
                TimeToLiveSeconds = (int)SessionLifetime.TotalSeconds
            };

            if (await repository.CreateSessionAsync(session, cancellationToken))
            {
                return new StartDeviceLoginResponse($"{userCode}.{secret}", userCode, expiresAt, PollIntervalSeconds);
            }
        }

        throw new InvalidOperationException("Unable to allocate a device code. Please try again.");
    }

    public async Task<bool> ApproveAsync(string code, CancellationToken cancellationToken = default)
    {
        if (!IsUserCode(code))
        {
            return false;
        }

        var session = await repository.FindSessionAsync(DeviceLoginSecrets.HashSecret(code), cancellationToken);
        var now = clock.GetUtcNow();

        if (session is null || session.ExpiresAt <= now || session.ApprovedAt is not null)
        {
            return false;
        }

        session.ApprovedAt = now;

        if (!await repository.ApproveSessionAsync(session, cancellationToken))
        {
            return false;
        }

        await repository.EnsureTokenAsync(CreateToken(session, now), cancellationToken);

        return true;
    }

    public async Task<PollDeviceLoginResponse> PollAsync(string deviceCode, CancellationToken cancellationToken = default)
    {
        var parts = (deviceCode ?? string.Empty).Split('.');

        if (parts.Length != 2 || !IsUserCode(parts[0]) || parts[1].Length != 64 || !parts[1].All(Uri.IsHexDigit))
        {
            return new PollDeviceLoginResponse(DeviceLoginStatus.Invalid);
        }

        var session = await repository.FindSessionAsync(DeviceLoginSecrets.HashSecret(parts[0]), cancellationToken);

        if (session is null || !DeviceLoginSecrets.Matches(parts[1], session.DeviceSecretHash))
        {
            return new PollDeviceLoginResponse(DeviceLoginStatus.Invalid);
        }

        var now = clock.GetUtcNow();

        if (session.ExpiresAt <= now)
        {
            return new PollDeviceLoginResponse(DeviceLoginStatus.Expired);
        }

        if (session.ApprovedAt is null)
        {
            return new PollDeviceLoginResponse(DeviceLoginStatus.Pending);
        }

        var tokenRecord = CreateToken(session, now);

        if (tokenRecord.ExpiresAt <= now)
        {
            return new PollDeviceLoginResponse(DeviceLoginStatus.Expired);
        }

        // Repair a failed token write after the conditional approval succeeded.
        await repository.EnsureTokenAsync(tokenRecord, cancellationToken);

        return new PollDeviceLoginResponse(DeviceLoginStatus.Approved, DeviceLoginSecrets.DeriveToken(parts[1]), tokenRecord.ExpiresAt);
    }

    private static bool IsUserCode(string? code) => code is { Length: 8 } && code.All(c => c is >= '0' and <= '9');

    private static LoginToken CreateToken(DeviceLoginSession session, DateTimeOffset now) => new()
    {
        Id = session.TokenHash,
        UserId = session.UserId,
        ExpiresAt = session.ApprovedAt!.Value.Add(TokenLifetime),
        TimeToLiveSeconds = Math.Max(1, (int)Math.Ceiling((session.ApprovedAt!.Value.Add(TokenLifetime) - now).TotalSeconds))
    };
}
