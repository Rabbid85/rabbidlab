using System;
using System.Collections.Generic;

namespace RabbidLab.Setup;

/// <summary>what the last page says when the service didn't start, and what to do about it</summary>
public sealed class StartFix
{
    public string Title = "The Rabbid Lab service did not start";
    public string Summary = "";
    public List<string> Steps = new List<string>();

    /// <summary>a command or the program's hash, with a Copy button</summary>
    public string CopyLabel;
    public string CopyText;

    /// <summary>shows a button that lets Setup fix it</summary>
    public bool CanAllow;
    public string AllowText;

    /// <summary>the button only starts the service, Defender stays as it is</summary>
    public bool Retry;
}

/// <summary>everything is installed, but the service didn't start</summary>
public sealed class ServiceStartException(StartFix fix, Exception inner) : InvalidOperationException(fix.Summary, inner)
{
    public StartFix Fix { get; } = fix;
}
