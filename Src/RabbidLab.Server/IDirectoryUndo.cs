namespace RabbidLab.Server;

public interface IDirectoryUndo
{
    /// <summary>won't touch it when somebody changed it again since. Says what it did in a sentence</summary>
    Task<string> Undo(Change change, CancellationToken stop);
}
