namespace RabbidLab.Server;

public enum LockState
{
    Open,
    Wait,
    Locked,
}

/// <summary>Seconds until the next try, Just when this wrong password is the one that locked it</summary>
public readonly record struct LockAnswer(LockState State, int Seconds = 0, bool Just = false);

/// <summary>whose count a try goes on. The server itself and a browser that signed in before have their own</summary>
public readonly record struct Asker(string? Browser = null, bool Here = false);

/// <summary>a wrong password or code to be counted</summary>
public sealed record WrongTry(string Key, string? From, Asker Asker = default)
{
    /// <summary>an account here, only those are kept by name</summary>
    public bool IsKnown { get; init; }

    /// <summary>this many lock the name</summary>
    public int Most { get; init; } = SignInLocks.Most;

    /// <summary>the code was right and the password wrong, so they have the phone</summary>
    public bool IsHeavy { get; init; }
}

/// <summary>an account that's locked, the way Settings shows it</summary>
public sealed record LockedAccount(string Key, string Name, int Wrong, DateTime? Since, string? From);
