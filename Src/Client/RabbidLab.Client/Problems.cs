using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.Serialization;

namespace RabbidLab.Client;

/// <summary>something that went wrong in the client: where, what, when it last did, and how many times</summary>
[DataContract]
internal sealed class ProblemReport
{
    [DataMember(Name = "area")]
    public string Area { get; set; } = "";

    [DataMember(Name = "message")]
    public string Message { get; set; } = "";

    /// <summary>ISO 8601</summary>
    [DataMember(Name = "at")]
    public string At { get; set; } = "";

    [DataMember(Name = "count")]
    public int Count { get; set; } = 1;
}

/// <summary>problems waiting for the next check-in. They're in a file, so a restart doesn't lose them</summary>
internal static class Problems
{
    private const int Most = 20;
    private const int LongestMessage = 300;
    private static readonly object Gate = new();

    private static string FilePath => Folder.Kept("problems.json");

    public static void Note(string area, string message)
    {
        var text = message.Trim();
        if (text.Length > LongestMessage)
        {
            text = text.Substring(0, LongestMessage);
        }

        Change(problems =>
        {
            var now = DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture);
            if (Find(problems, area, text) is { } same)
            {
                same.Count++;
                same.At = now;
                return;
            }

            problems.Add(new ProblemReport { Area = area, Message = text, At = now });
            if (problems.Count > Most)
            {
                problems.RemoveAt(0);
            }
        });
    }

    /// <summary>what the next check-in sends, null when there's nothing</summary>
    public static List<ProblemReport>? Waiting()
    {
        lock (Gate)
        {
            var problems = Load();
            return problems.Count == 0 ? null : problems;
        }
    }

    /// <summary>the server has these. One that happened again meanwhile stays, with only the new times counted</summary>
    public static void Sent(List<ProblemReport> sent)
    {
        Change(problems =>
        {
            foreach (var report in sent)
            {
                if (Find(problems, report.Area, report.Message) is not { } kept)
                {
                    continue;
                }

                if (kept.At == report.At || kept.Count <= report.Count)
                {
                    problems.Remove(kept);
                }
                else
                {
                    kept.Count -= report.Count;
                }
            }
        });
    }

    private static ProblemReport? Find(List<ProblemReport> problems, string area, string message) =>
        problems.FirstOrDefault(problem => problem.Area == area && problem.Message == message);

    private static void Change(Action<List<ProblemReport>> change)
    {
        try
        {
            lock (Gate)
            {
                var problems = Load();
                change(problems);
                Save(problems);
            }
        }
        catch (Exception e) when (Errors.IsNoAccess(e) || e is SerializationException)
        {
            // a problem that matters happens again, and one that was sent twice gets counted by the server
        }
    }

    private static List<ProblemReport> Load() => JsonFile.TryRead<List<ProblemReport>>(FilePath) ?? new List<ProblemReport>();

    private static void Save(List<ProblemReport> problems)
    {
        if (problems.Count == 0)
        {
            File.Delete(FilePath);
        }
        else
        {
            WholeFile.Write(FilePath, JsonFile.Json(problems));
        }
    }
}
