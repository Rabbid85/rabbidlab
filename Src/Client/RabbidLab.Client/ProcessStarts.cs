using System;
using System.ComponentModel;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

namespace RabbidLab.Client;

/// <summary>a program that started, or was running already</summary>
internal sealed class StartedProgram
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public byte[]? Sid { get; set; }
    public bool WasRunning { get; set; }
}

/// <summary>every program that starts, straight from the kernel. WMI falls far behind when Windows has been on for days</summary>
internal sealed partial class ProcessStarts : IDisposable
{
    private const string SessionName = "Rabbid Lab Client";

    private readonly Action<StartedProgram> tell;
    private readonly Action whenStopped;

    // Windows calls it, so it has to stay
    private readonly EventCallback callback;
    private volatile bool haveStopped;
    private volatile bool isDisposed;

    /// <summary>only administrators and SYSTEM may listen</summary>
    public ProcessStarts(Action<StartedProgram> tell, Action whenStopped)
    {
        this.tell = tell;
        this.whenStopped = whenStopped;
        callback = Arrived;
        StartSession();
        try
        {
            var source = Open();
            new Thread(() => Read(source)) { IsBackground = true, Name = "Program starts" }.Start();
        }
        catch
        {
            StopSession();
            throw;
        }
    }

    /// <summary>somebody ended the session</summary>
    public bool HaveStopped => haveStopped;

    public void Dispose()
    {
        if (!isDisposed)
        {
            isDisposed = true;
            StopSession();
        }
    }

    /// <summary>reads a Process event of the kernel, null when it's cut short</summary>
    internal static StartedProgram? ReadStart(byte[] data, int version, int pointer)
    {
        // a pointer, its id, its parent, its session, an exit code, and from version 3 on a bit more
        var user = pointer + 16;
        if (version >= 3)
        {
            user += pointer;
        }
        if (version >= 4)
        {
            user += 4;
        }
        if (data.Length < user + 4)
        {
            return null;
        }

        var name = user + 4;
        byte[]? sid = null;
        if (BitConverter.ToInt32(data, user) != 0)
        {
            // two pointers in front of the SID, its second byte says how long it is
            var start = user + 2 * pointer;
            if (data.Length < start + 2)
            {
                return null;
            }

            name = start + 8 + 4 * data[start + 1];
            sid = data.Skip(start).Take(name - start).ToArray();
        }

        return new StartedProgram
        {
            Id = BitConverter.ToInt32(data, pointer),
            Name = Encoding.UTF8.GetString(data.Skip(name).TakeWhile(letter => letter != 0).ToArray()),
            Sid = sid,
        };
    }

    private static void StartSession()
    {
        var error = TryStartSession();
        if (error == AlreadyExists)
        {
            // left behind by a client that was killed
            StopSession();
            error = TryStartSession();
        }
        if (error != 0)
        {
            throw new Win32Exception(error);
        }
    }

    private static int TryStartSession()
    {
        using var properties = new SessionProperties();
        return StartTrace(out _, SessionName, properties.Address);
    }

    private static void StopSession()
    {
        using var properties = new SessionProperties();
        ControlTrace(0, SessionName, properties.Address, StopCode);
    }

    private ulong Open()
    {
        var log = new LogFile { LoggerName = SessionName, Mode = RealTime | AsEventRecord, Callback = callback };
        var source = OpenTrace(ref log);
        if (source == ulong.MaxValue || source == uint.MaxValue)
        {
            throw new Win32Exception(Marshal.GetLastWin32Error());
        }

        return source;
    }

    // comes back when the session ends
    private void Read(ulong source)
    {
        ProcessTrace(new[] { source }, 1, IntPtr.Zero, IntPtr.Zero);
        CloseTrace(source);
        if (!isDisposed)
        {
            haveStopped = true;
            whenStopped();
        }
    }

    private void Arrived(ref EventRecord happened)
    {
        try
        {
            // the ones that were running already come too, with another code
            if (happened.Provider != KernelProcess || happened.Opcode != Started)
            {
                return;
            }

            var data = new byte[happened.DataLength];
            Marshal.Copy(happened.Data, data, 0, data.Length);
            if (ReadStart(data, happened.Version, (happened.Flags & Is64Bit) != 0 ? 8 : 4) is { } started)
            {
                tell(started);
            }
        }
        catch (Exception)
        {
            // it's Windows' own thread, anything that leaves here takes the service down
        }
    }
}
