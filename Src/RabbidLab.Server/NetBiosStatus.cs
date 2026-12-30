using System.Text;
using RabbidLab.Shared;

namespace RabbidLab.Server;

/// <summary>asks a computer its NetBIOS name, what nbtstat -A does</summary>
public static class NetBiosStatus
{
    public const int Port = 137;

    private const int CountAt = 56;
    private const int NamesAt = 57;
    private const int NameSize = 18;
    private const int NameLength = 15;
    private const int GroupBit = 0x80;

    /// <summary>a node status request for *</summary>
    public static readonly byte[] Question = BuildQuestion();

    private static byte[] BuildQuestion()
    {
        var question = new byte[50];
        question[0] = 0x52; // any transaction id will do
        question[1] = 0x4C;
        question[5] = 1; // one question
        question[12] = 0x20; // * padded with zeros, in NetBIOS encoding
        Encoding.ASCII.GetBytes("CK" + new string('A', 30)).CopyTo(question, 13);
        question[47] = 0x21; // NBSTAT
        question[49] = 0x01; // IN
        return question;
    }

    /// <summary>the computer's own name, and the MAC after the last name</summary>
    public static (string? Name, string? Mac) Read(byte[] answer)
    {
        if (answer.Length < NamesAt)
        {
            return (null, null);
        }
        return (ComputerName(answer), Mac(answer));
    }

    // type 00 and not a group, that would be its domain
    private static string? ComputerName(byte[] answer)
    {
        for (var i = 0; i < answer[CountAt]; i++)
        {
            var at = NamesAt + i * NameSize;
            if (at + NameSize > answer.Length)
            {
                return null;
            }
            var isGroup = (answer[at + NameLength + 1] & GroupBit) != 0;
            if (answer[at + NameLength] == 0 && !isGroup)
            {
                return PlainText.Trimmed(Encoding.ASCII.GetString(answer, at, NameLength));
            }
        }
        return null;
    }

    private static string? Mac(byte[] answer)
    {
        var mac = answer.Skip(NamesAt + answer[CountAt] * NameSize).Take(6).ToArray();
        return mac.Length == 6 && mac.Any(part => part != 0) ? WakeOnLan.Text(mac) : null;
    }
}
