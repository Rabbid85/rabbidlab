using System;
using System.IO;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Security;

namespace RabbidLab.Client;

/// <summary>what the client keeps on disk</summary>
internal static class JsonFile
{
    /// <summary>null when it isn't there yet. Throws when it can't be read, that's not the same</summary>
    public static T? Read<T>(string path) where T : class
    {
        if (!File.Exists(path))
        {
            return null;
        }

        // the service has to be able to replace it while the window reads
        using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        return new DataContractJsonSerializer(typeof(T)).ReadObject(file) as T;
    }

    /// <summary>null when it can't be read either, for what comes again by itself</summary>
    public static T? TryRead<T>(string path) where T : class
    {
        try
        {
            return Read<T>(path);
        }
        catch (Exception e) when (IsFileProblem(e))
        {
            return null;
        }
    }

    /// <summary>false when it couldn't be written, the old one is still there then</summary>
    public static bool TryWrite<T>(string path, T content) where T : class
    {
        try
        {
            WholeFile.Write(path, Json(content));
            return true;
        }
        catch (Exception e) when (IsFileProblem(e))
        {
            return false;
        }
    }

    public static byte[] Json<T>(T content) where T : class
    {
        using var json = new MemoryStream();
        new DataContractJsonSerializer(typeof(T)).WriteObject(json, content);
        return json.ToArray();
    }

    private static bool IsFileProblem(Exception e) =>
        e is IOException or UnauthorizedAccessException or SecurityException or SerializationException;
}
