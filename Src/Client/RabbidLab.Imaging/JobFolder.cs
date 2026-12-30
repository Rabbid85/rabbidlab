using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;

namespace RabbidLab.Imaging;

/// <summary>the folder a job leaves on a computer's own drive before it restarts into Windows PE</summary>
internal static class JobFolder
{
    /// <summary>what the job writes into it, the token of its install or capture</summary>
    [DataContract]
    private sealed class JobToken
    {
        [DataMember(Name = "token")]
        public string? Token { get; set; }
    }

    public static IEnumerable<string> FindDrives() => DriveInfo.GetDrives()
        .Where(drive => drive.DriveType == DriveType.Fixed && drive.IsReady)
        .Select(drive => drive.RootDirectory.FullName);

    /// <summary>null when the file isn't there or isn't the job's</summary>
    public static string? ReadToken(string file)
    {
        try
        {
            using var stream = File.OpenRead(file);
            var job = (JobToken) new DataContractJsonSerializer(typeof(JobToken)).ReadObject(stream);
            return job.Token ?? "";
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or SerializationException)
        {
            return null;
        }
    }

    public static void Delete(string folder)
    {
        try
        {
            Directory.Delete(folder, recursive: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // not there, or it stays, which harms nothing
        }
    }
}
