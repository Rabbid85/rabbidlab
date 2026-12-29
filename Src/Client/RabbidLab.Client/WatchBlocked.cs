using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;

namespace RabbidLab.Client;

[DataContract]
internal sealed class BlockedFile
{
    [DataMember(Name = "program")] public string Program { get; set; } = "";
    [DataMember(Name = "path")] public string Path { get; set; } = "";
    [DataMember(Name = "hash", EmitDefaultValue = false)] public string? Hash { get; set; }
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
            var files = Read();
            var isNew = !files.Any(one => one.Program == file.Program && IsSame(one, file));

            // written down first, one we forget could never be unblocked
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
            var files = Read();
            if (files.Count == 0)
            {
                return;
            }

            var left = files.Where(stays).ToList();
            foreach (var file in files.Except(left).ToList())
            {
                var isNeeded = left.Any(one => IsSame(one, file));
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

    private static bool IsSame(BlockedFile one, BlockedFile other) => string.Equals(one.Path, other.Path, StringComparison.OrdinalIgnoreCase);

    private List<BlockedFile> Read()
    {
        try
        {
            if (!File.Exists(keptIn))
            {
                return new List<BlockedFile>();
            }
            using var stream = File.OpenRead(keptIn);
            return new DataContractJsonSerializer(typeof(List<BlockedFile>)).ReadObject(stream) as List<BlockedFile> ?? new List<BlockedFile>();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or SerializationException)
        {
            return new List<BlockedFile>();
        }
    }

    private bool Write(IEnumerable<BlockedFile> files)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(keptIn)!);
            using var stream = File.Create(keptIn);
            new DataContractJsonSerializer(typeof(List<BlockedFile>)).WriteObject(stream, files.ToList());
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or SerializationException)
        {
            return false;
        }
    }
}
