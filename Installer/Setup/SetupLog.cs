using System;
using System.IO;
using System.Text;

namespace RabbidLab.Setup;

/// <summary>the log file, and the step the window shows</summary>
public sealed class SetupLog(Action<string, double> report) : IDisposable
{
    private StreamWriter file;

    /// <summary>the last file opened, for View log</summary>
    public string Path { get; private set; }

    public bool IsOpen => file != null;

    public void Open(string path)
    {
        Path = path;
        file = new StreamWriter(path, append: true, Encoding.UTF8);
    }

    /// <summary>progress is 0 to 1</summary>
    public void Step(string what, double progress)
    {
        Progress(what, progress);
        Write(what + "...");
    }

    public void Progress(string what, double progress) => report?.Invoke(what, progress);

    public void Write(string line)
    {
        file?.WriteLine(line);
        file?.Flush();
    }

    public void Dispose()
    {
        file?.Dispose();
        file = null;
    }
}
