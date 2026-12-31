using System.Text;
using RabbidLab.Client;

namespace RabbidLab.Tests;

/// <summary>what the client reads out of the kernel's event for a program that starts. Listening itself needs an administrator</summary>
public sealed class ProcessStartsTests
{
    private const int Id = 48212;

    // S-1-5-21-1-2-3-1001
    private static readonly byte[] Person = [1, 5, 0, 0, 0, 0, 0, 5, 21, 0, 0, 0, 1, 0, 0, 0, 2, 0, 0, 0, 3, 0, 0, 0, 0xE9, 3, 0, 0];

    [Theory]
    [InlineData(2, 8)]
    [InlineData(3, 8)]
    [InlineData(4, 8)]
    [InlineData(3, 4)]
    [InlineData(4, 4)]
    public void The_id_the_name_and_the_person_are_read_in_every_version_in_32_and_64_bit(int version, int pointer)
    {
        var started = ProcessStarts.ReadStart(Event(version, pointer, Person), version, pointer);

        Assert.NotNull(started);
        Assert.Equal(Id, started.Id);
        Assert.Equal("notepad.exe", started.Name);
        Assert.Equal(Person, started.Sid);
        Assert.False(started.WasRunning);
    }

    [Fact]
    public void Without_a_person_the_name_is_still_read()
    {
        var started = ProcessStarts.ReadStart(Event(4, 8, null), 4, 8);

        Assert.Equal("notepad.exe", started?.Name);
        Assert.Null(started?.Sid);
    }

    [Fact]
    public void An_event_cut_short_never_throws()
    {
        var whole = Event(4, 8, Person);

        for (var length = 0; length < whole.Length; length++)
        {
            ProcessStarts.ReadStart(whole[..length], 4, 8);
        }

        Assert.Null(ProcessStarts.ReadStart(whole[..20], 4, 8));
    }

    // Process_V2 to Process_V4_TypeGroup1, as Windows describes them
    private static byte[] Event(int version, int pointer, byte[]? person)
    {
        using var bytes = new MemoryStream();
        bytes.Write(new byte[pointer]);
        foreach (var number in new[] { Id, 700, 1, 259 })
        {
            bytes.Write(BitConverter.GetBytes(number));
        }
        if (version >= 3)
        {
            bytes.Write(new byte[pointer]);
        }
        if (version >= 4)
        {
            bytes.Write(BitConverter.GetBytes(0));
        }

        if (person is null)
        {
            bytes.Write(new byte[4]);
        }
        else
        {
            bytes.Write(Enumerable.Repeat((byte) 7, 2 * pointer).ToArray());
            bytes.Write(person);
        }

        bytes.Write(Encoding.UTF8.GetBytes("notepad.exe\0"));
        bytes.Write(Encoding.Unicode.GetBytes("notepad.exe C:\\notes.txt\0"));
        return bytes.ToArray();
    }
}
