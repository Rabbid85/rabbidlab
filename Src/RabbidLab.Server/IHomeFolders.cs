namespace RabbidLab.Server;

/// <summary>home folders on a share</summary>
public interface IHomeFolders
{
    /// <summary>the user gets full control, same as the Home folder box in ADUC. Gives back where it is</summary>
    Task<string> Create(string path, string sid, CancellationToken stop);

    /// <summary>gives back where it is now</summary>
    Task<string> Move(string path, string intoFolder, CancellationToken stop);

    /// <summary>gone for good, there's no recycle bin on a share</summary>
    Task Delete(string path, CancellationToken stop);
}
