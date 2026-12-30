using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace RabbidLab.Server;

/// <summary>Entra Connect: finding it, the script its server runs, and what came back</summary>
public static partial class SyncEntra
{
    private const string ResultMark = "RESULT ";

    /// <summary>Kind is "connect" for Entra Connect or "cloud" for Entra Cloud Sync, that one has no server</summary>
    public sealed record Found(string Kind, string? Server, string? Tenant);

    /// <summary>Sent is how many objects went to Entra ID, Next when it syncs again by itself</summary>
    public sealed record Said(bool Ok, string? Error, DateTime? Next = null, int? Sent = null);

    /// <summary>its MSOL_ account's description says which server it runs on</summary>
    public static string? Server(string? description) => Named(RunningOn(), description)?.ToUpperInvariant();

    public static string? Tenant(string? description) => Named(SyncingTo(), description)?.TrimEnd('.').ToLowerInvariant();

    public static Found? Connect(string? description) =>
        Server(description) is { } server ? new Found("connect", server, Tenant(description)) : null;

    /// <summary>the gMSA the Cloud Sync agents run as, older ones are called pGMSA_ and an id</summary>
    public static bool CloudSyncAccount(string? account) =>
        account is not null
        && (account.StartsWith("provAgentgMSA", StringComparison.OrdinalIgnoreCase) || account.StartsWith("pGMSA_", StringComparison.OrdinalIgnoreCase));

    /// <summary>waits for a running sync, starts its own, waits for that and prints one RESULT line</summary>
    public static string Script(bool full) => """
        $ErrorActionPreference = 'Stop'
        try {
          Import-Module ADSync
          $waited = $false
          $until = (Get-Date).AddMinutes(10)
          while ((Get-ADSyncScheduler).SyncCycleInProgress) { $waited = $true; if ((Get-Date) -gt $until) { throw 'A sync was already running and did not finish within 10 minutes.' }; Start-Sleep -Seconds 5 }
          $started = (Get-Date).ToUniversalTime()
          Start-ADSyncSyncCycle -PolicyType KIND | Out-Null
          Start-Sleep -Seconds 5
          $until = (Get-Date).AddMinutes(170)
          while ((Get-ADSyncScheduler).SyncCycleInProgress) { if ((Get-Date) -gt $until) { break }; Start-Sleep -Seconds 5 }
          $s = Get-ADSyncScheduler
          $runs = @(Get-ADSyncRunProfileResult -NumberRequested 30 | Where-Object { $_.StartDate.ToUniversalTime() -ge $started.AddSeconds(-30) } | ForEach-Object {
            $sent = 0; foreach ($r in @($_.RunStepResults)) { $sent += [int]$r.ExportAdd + [int]$r.ExportUpdate + [int]$r.ExportRename + [int]$r.ExportDelete }
            [pscustomobject]@{ connector = [string]$_.ConnectorName; profile = [string]$_.RunProfileName; result = [string]$_.Result; sent = $sent } })
          'RESULT ' + ([pscustomobject]@{ ok = $true; waited = $waited; done = -not $s.SyncCycleInProgress; next = $s.NextSyncCycleStartTimeInUTC; runs = $runs } | ConvertTo-Json -Depth 4 -Compress)
        } catch {
          'RESULT ' + ([pscustomobject]@{ ok = $false; error = $_.Exception.Message } | ConvertTo-Json -Compress)
        }
        """.Replace("KIND", full ? "Initial" : "Delta", StringComparison.Ordinal);

    public static Said Read(string? output)
    {
        var line = output?.Split('\n').Select(line => line.Trim()).LastOrDefault(line => line.StartsWith(ResultMark, StringComparison.Ordinal));
        if (line is null)
        {
            return new Said(false, "The Entra Connect server returned no result.");
        }

        JsonElement answer;
        try
        {
            answer = JsonElement.Parse(line[ResultMark.Length..]);
        }
        catch (JsonException)
        {
            return new Said(false, "The result from the Entra Connect server could not be read.");
        }

        return answer.IsTrue("ok")
            ? new Said(true, null, ToTime(answer.Text("next")), CountSent(answer))
            : new Said(false, ToProblem(answer.Text("error") ?? ""));
    }

    private static DateTime? ToTime(string? text)
    {
        const DateTimeStyles utc = DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal;
        return DateTime.TryParse(text, CultureInfo.InvariantCulture, utc, out var time) ? time : null;
    }

    private static int? CountSent(JsonElement answer) =>
        answer.At("runs") is { ValueKind: JsonValueKind.Array }
            ? (int) answer.Items("runs").Where(run => IsEntra(run.Text("connector"))).Sum(run => run.Number("sent") ?? 0)
            : null;

    // the connector to Entra ID is named after the tenant or ends in AAD
    private static bool IsEntra(string? connector) =>
        connector is not null
        && (connector.Contains("onmicrosoft.com", StringComparison.OrdinalIgnoreCase) || connector.EndsWith("AAD", StringComparison.OrdinalIgnoreCase));

    private static string ToProblem(string error)
    {
        bool Says(string word) => error.Contains(word, StringComparison.OrdinalIgnoreCase);

        return error switch
        {
            "" => "The sync could not be started.",
            _ when Says("ADSync") && Says("module") => "Entra Connect is not installed on that server.",
            _ when Says("already") => error,
            _ when Says("denied") => "Access denied when starting the sync on the Entra Connect server.",
            _ => $"{error.TrimEnd('.')}.",
        };
    }

    private static string? Named(Regex pattern, string? description) =>
        description is not null && pattern.Match(description) is { Success: true } match ? match.Groups[1].Value : null;

    [GeneratedRegex(@"running on computer\s+([A-Za-z0-9][A-Za-z0-9-]{0,62})", RegexOptions.IgnoreCase)]
    private static partial Regex RunningOn();

    [GeneratedRegex(@"synchronize to tenant\s+([A-Za-z0-9][A-Za-z0-9.-]*)", RegexOptions.IgnoreCase)]
    private static partial Regex SyncingTo();
}
