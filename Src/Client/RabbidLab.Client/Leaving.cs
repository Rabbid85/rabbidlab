using System;

namespace RabbidLab.Client;

/// <summary>the installer runs this as SYSTEM right before it removes the client. What we blocked would stay blocked for good</summary>
internal static class Leaving
{
    public const string Argument = "--leaving";

    public static int Run()
    {
        // started by hand on a locked computer it does nothing
        if (!Removal.Allowed)
        {
            return 1;
        }

        var isDone = Try(NetBlock.Leave);
        isDone &= Try(Watch.LetGo);
        return isDone ? 0 : 1;
    }

    // one that fails doesn't stop the other, or the uninstall
    private static bool Try(Action step)
    {
        try
        {
            step();
            return true;
        }
        catch (Exception e)
        {
            Journal.Write($"The Rabbid Lab client could not unblock everything before it was uninstalled: {e.Message}");
            return false;
        }
    }
}
