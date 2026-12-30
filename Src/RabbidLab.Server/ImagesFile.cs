namespace RabbidLab.Server;

/// <summary>a reference computer's Windows, captured into a WIM file</summary>
public sealed class WinImage
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string? About { get; set; }
    public string? Os { get; set; }

    /// <summary>name of the reference computer</summary>
    public string From { get; set; } = "";

    public string File { get; set; } = "";
    public long Size { get; set; }
    public string Hash { get; set; } = "";

    /// <summary>names of what was installed on the reference computer</summary>
    public List<string> Software { get; set; } = [];

    public string? By { get; set; }
    public DateTime Captured { get; set; }
}

/// <summary>a capture that's running or failed</summary>
public sealed class ImageCapture
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string Client { get; set; } = "";
    public string Computer { get; set; } = "";
    public string? Os { get; set; }
    public List<string> Software { get; set; } = [];
    public string? By { get; set; }
    public DateTime Started { get; set; }
    public DateTime Heard { get; set; }

    /// <summary>the job that runs Sysprep on the reference computer</summary>
    public string? Job { get; set; }

    /// <summary>the reference computer has the token, this is its SHA-256</summary>
    public string TokenHash { get; set; } = "";

    public string State { get; set; } = Images.Preparing;
    public int Percent { get; set; }
    public string? Problem { get; set; }
    public string File { get; set; } = "";
}

public sealed class ImagesFile
{
    /// <summary>where new images are saved, null is the Images folder in the data folder</summary>
    public string? Folder { get; set; }

    public List<WinImage> Images { get; set; } = [];
    public List<ImageCapture> Captures { get; set; } = [];
}
