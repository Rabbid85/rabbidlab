using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.Serialization;

namespace RabbidLab.Client;

[DataContract]
internal sealed class BlockedFile
{
    [DataMember(Name = "program")] public string Program { get; set; } = "";
    [DataMember(Name = "path")] public string Path { get; set; } = "";
    [DataMember(Name = "hash", EmitDefaultValue = false)] public string? Hash { get; set; }

    public bool IsSameFile(BlockedFile other) => string.Equals(Path, other.Path, StringComparison.OrdinalIgnoreCase);
}

/// <summary>the files we blocked, written down so each can be unblocked again</summary>
internal sealed class WatchBlocked
{
    private readonly string keptIn;
    private readonly object gate = new();

    public WatchBlocked(string keptIn)
    {
        this.keptIn = keptIn;
    }

    public bool Block(BlockedFile file)
    {
        lock (gate)
        {
            if (Read() is not { } files)
            {
                return false;
            }

            // written down first, one we forget could never be unblocked
            var isNew = !files.Any(one => one.Program == file.Program && one.IsSameFile(file));
            if (isNew && !Write(files.Concat(new[] { file })))
            {
                return false;
            }
            if (FileBlock.Block(file.Path))
            {
                return true;
            }

            if (isNew)
            {
                Write(files);
            }

            return false;
        }
    }

    /// <summary>unblocks the ones that don't stay. One that can't be right now is tried again next time</summary>
    public void Keep(Func<BlockedFile, bool> stays)
    {
        lock (gate)
        {
            if (Read() is not { Count: > 0 } files)
            {
                return;
            }

            var left = files.Where(stays).ToList();
            foreach (var file in files.Except(left).ToList())
            {
                var isNeeded = left.Any(one => one.IsSameFile(file));
                if (!isNeeded && File.Exists(file.Path) && !FileBlock.Unblock(file.Path))
                {
                    left.Add(file);
                }
            }

            if (left.Count != files.Count)
            {
                Write(left);
            }
        }
    }

    // null when it can't be read right now, writing it then would forget all of them
    private List<BlockedFile>? Read()
    {
        try
        {
            return JsonFile.Read<List<BlockedFile>>(keptIn) ?? new List<BlockedFile>();
        }
        catch (SerializationException)
        {
            // half a file never gets better
            return new List<BlockedFile>();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private bool Write(IEnumerable<BlockedFile> files) => JsonFile.TryWrite(keptIn, files.ToList());
}
