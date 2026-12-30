using System;
using System.ComponentModel;
using System.IO;
using System.Management;
using System.Runtime.InteropServices;
using System.Security;

namespace RabbidLab.Client;

/// <summary>what went wrong, sorted the few ways we care about</summary>
internal static class Errors
{
    /// <summary>no rights, or the disk said no</summary>
    public static bool IsNoAccess(Exception e) => e is IOException or UnauthorizedAccessException or SecurityException;

    /// <summary>WMI doesn't have it, or won't say</summary>
    public static bool IsNoAnswer(Exception e) => e is ManagementException or COMException or UnauthorizedAccessException;

    /// <summary>its message without the period, to put in a sentence</summary>
    public static string MessageOf(Exception e) => e.Message.Trim().TrimEnd('.');

    /// <summary>what Windows calls an error code</summary>
    public static string OfWindows(int error) => MessageOf(new Win32Exception(error));
}
