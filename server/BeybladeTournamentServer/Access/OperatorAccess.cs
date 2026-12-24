using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace BeybladeTournamentServer.Access;

public sealed record OperatorLogin(string Token, string Name);

/// <summary>
/// The operator PIN and who is logged in with it. Everyone else can only watch.
/// Logins survive a server restart, so a crash mid-event does not lock the operator out.
/// </summary>
public sealed partial class OperatorAccess
{
    private const int HashIterations = 100_000;
    private const int MaxNameLength = 32;
    private const int MaxLogins = 50;
    private const int FreeAttempts = 5;
    private static readonly TimeSpan LoginLifetime = TimeSpan.FromDays(30);
    private static readonly TimeSpan LongestWait = TimeSpan.FromMinutes(15);

    private sealed record StoredLogin(string TokenHash, string Name, DateTimeOffset CreatedAt);

    private sealed record Stored(string? PinSalt, string? PinHash, List<StoredLogin> Logins);

    private sealed record Failures(int Count, DateTimeOffset BlockedUntil);

    private readonly Lock _lock = new();
    private readonly string _file;
    private readonly TimeProvider _time;
    private readonly Dictionary<string, Failures> _failures = [];
    private Stored _stored;

    public OperatorAccess(string file, TimeProvider time)
    {
        _file = file;
        _time = time;
        _stored = File.Exists(file)
            ? JsonSerializer.Deserialize<Stored>(File.ReadAllText(file)) ?? new Stored(null, null, [])
            : new Stored(null, null, []);
    }

    public bool IsPinSet
    {
        get { lock (_lock) return _stored.PinHash is not null; }
    }

    /// <summary>The operator's name, or null if this token is not (or no longer) logged in.</summary>
    public string? FindOperator(string? token)
    {
        if (string.IsNullOrEmpty(token)) return null;
        var hash = HashToken(token);
        lock (_lock)
        {
            return _stored.Logins.FirstOrDefault(login => login.TokenHash == hash && !IsExpired(login))?.Name;
        }
    }

    /// <summary>Sets a new PIN, logs everyone else out and logs this operator in.</summary>
    public OperatorLogin SetPin(string? pin, string? name)
    {
        pin = (pin ?? string.Empty).Trim();
        if (!PinFormat().IsMatch(pin)) throw new ArgumentException("The PIN must be 4 to 12 digits.");
        var cleanName = CleanName(name);

        var salt = RandomNumberGenerator.GetBytes(16);
        lock (_lock)
        {
            _stored = new Stored(Convert.ToBase64String(salt), Convert.ToBase64String(HashPin(pin, salt)), []);
            _failures.Clear();
            return AddLogin(cleanName);
        }
    }

    /// <exception cref="InvalidOperationException">No PIN exists, the PIN is wrong, or there were too many tries.</exception>
    public OperatorLogin LogIn(string? pin, string? name, string address)
    {
        var cleanName = CleanName(name);
        lock (_lock)
        {
            if (_stored.PinHash is null || _stored.PinSalt is null)
            {
                throw new InvalidOperationException(
                    "No operator PIN has been set. Set one on the computer that runs the server.");
            }

            var now = _time.GetUtcNow();
            var failures = _failures.GetValueOrDefault(address, new Failures(0, DateTimeOffset.MinValue));
            if (failures.BlockedUntil > now)
            {
                throw new InvalidOperationException(
                    $"Too many wrong PINs. Try again in {DescribeWait(failures.BlockedUntil - now)}.");
            }

            var expected = Convert.FromBase64String(_stored.PinHash);
            var actual = HashPin((pin ?? string.Empty).Trim(), Convert.FromBase64String(_stored.PinSalt));
            if (!CryptographicOperations.FixedTimeEquals(expected, actual))
            {
                throw new InvalidOperationException(RecordFailure(address, failures.Count + 1, now));
            }

            _failures.Remove(address);
            return AddLogin(cleanName);
        }
    }

    public void LogOut(string? token)
    {
        if (string.IsNullOrEmpty(token)) return;
        var hash = HashToken(token);
        lock (_lock)
        {
            if (_stored.Logins.RemoveAll(login => login.TokenHash == hash) > 0) Save();
        }
    }

    private string RecordFailure(string address, int count, DateTimeOffset now)
    {
        var wait = TimeSpan.Zero;
        if (count >= FreeAttempts)
        {
            // 30 seconds, then 1, 2, 4, 8 and at most 15 minutes between further tries.
            wait = TimeSpan.FromSeconds(30 * Math.Pow(2, Math.Min(count - FreeAttempts, 10)));
            if (wait > LongestWait) wait = LongestWait;
        }

        _failures[address] = new Failures(count, now + wait);
        return wait > TimeSpan.Zero
            ? $"Wrong PIN. Try again in {DescribeWait(wait)}."
            : "Wrong PIN.";
    }

    private OperatorLogin AddLogin(string name)
    {
        var token = Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(32));
        _stored.Logins.RemoveAll(IsExpired);
        _stored.Logins.Add(new StoredLogin(HashToken(token), name, _time.GetUtcNow()));
        if (_stored.Logins.Count > MaxLogins) _stored.Logins.RemoveRange(0, _stored.Logins.Count - MaxLogins);
        Save();
        return new OperatorLogin(token, name);
    }

    private void Save()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(_file))!);
        var temporary = _file + ".tmp";
        File.WriteAllText(temporary, JsonSerializer.Serialize(_stored));
        if (!OperatingSystem.IsWindows())
        {
            File.SetUnixFileMode(temporary, UnixFileMode.UserRead | UnixFileMode.UserWrite);
        }

        File.Move(temporary, _file, overwrite: true);
    }

    private bool IsExpired(StoredLogin login) => login.CreatedAt + LoginLifetime < _time.GetUtcNow();

    private static string CleanName(string? name)
    {
        var clean = new string((name ?? string.Empty).Where(c => !char.IsControl(c)).ToArray()).Trim();
        if (clean.Length > MaxNameLength) throw new ArgumentException($"The name cannot exceed {MaxNameLength} characters.");
        return clean.Length == 0 ? "Operator" : clean;
    }

    private static string DescribeWait(TimeSpan wait) =>
        wait.TotalSeconds < 90
            ? $"{Math.Ceiling(wait.TotalSeconds)} seconds"
            : $"{Math.Ceiling(wait.TotalMinutes)} minutes";

    private static byte[] HashPin(string pin, byte[] salt) =>
        Rfc2898DeriveBytes.Pbkdf2(pin, salt, HashIterations, HashAlgorithmName.SHA256, 32);

    private static string HashToken(string token) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(token)));

    [GeneratedRegex("^[0-9]{4,12}$")]
    private static partial Regex PinFormat();
}
