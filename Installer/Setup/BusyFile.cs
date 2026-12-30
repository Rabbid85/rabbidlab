#nullable disable
using System;
using System.IO;
using System.Threading;

namespace RabbidLab.Setup;

/// <summary>the service and virus scanners hold a file for a moment, so everything gets ten tries</summary>
public static class BusyFile
{
    private const int Tries = 10;

    public static void Retry(Action action)
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                action();
                return;
            }
            catch (Exception problem) when (attempt < Tries && (problem is IOException || problem is UnauthorizedAccessException))
            {
                Thread.Sleep(500);
            }
        }
    }
}
