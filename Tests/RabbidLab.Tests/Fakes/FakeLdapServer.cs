using System.Formats.Asn1;
using System.Net;
using System.Net.Sockets;
using System.Text;

namespace RabbidLab.Tests;

/// <summary>a real LDAP server on loopback that cuts a search off at 1,000 like AD does, unless you ask for pages</summary>
public sealed class FakeLdapServer : IDisposable
{
    private const int MostInOneAnswer = 1000;
    private const string PagingOid = "1.2.840.113556.1.4.319";

    private const int Success = 0;
    private const int SizeLimitExceeded = 4;

    private static readonly Asn1Tag BindRequest = new(TagClass.Application, 0, true);
    private static readonly Asn1Tag BindResponse = new(TagClass.Application, 1, true);
    private static readonly Asn1Tag SearchRequest = new(TagClass.Application, 3, true);
    private static readonly Asn1Tag SearchEntry = new(TagClass.Application, 4, true);
    private static readonly Asn1Tag SearchDone = new(TagClass.Application, 5, true);
    private static readonly Asn1Tag AbandonRequest = new(TagClass.Application, 16);
    private static readonly Asn1Tag Controls = new(TagClass.ContextSpecific, 0, true);

    private readonly TcpListener listener = new(IPAddress.Loopback, 0);
    private readonly CancellationTokenSource stop = new();
    private readonly int computers;

    public FakeLdapServer(int computers)
    {
        this.computers = computers;
        listener.Start();
        _ = Task.Run(Accept);
    }

    public int Port => ((IPEndPoint) listener.LocalEndpoint).Port;

    public int Searches { get; private set; }

    public void Dispose()
    {
        stop.Cancel();
        listener.Stop();
        stop.Dispose();
    }

    private async Task Accept()
    {
        try
        {
            while (true)
            {
                var client = await listener.AcceptTcpClientAsync(stop.Token);
                _ = Task.Run(() => Talk(client));
            }
        }
        catch (Exception e) when (e is OperationCanceledException or SocketException or ObjectDisposedException)
        {
            // the test is over
        }
    }

    private void Talk(TcpClient client)
    {
        using (client)
        {
            var stream = client.GetStream();
            try
            {
                while (Answer(ReadMessage(stream)) is { } answer)
                {
                    stream.Write(answer);
                }
            }
            catch (IOException)
            {
                // hung up
            }
        }
    }

    // a tag, a length, then that many bytes
    private static byte[] ReadMessage(NetworkStream stream)
    {
        var head = new byte[2];
        stream.ReadExactly(head);

        var lengthBytes = (head[1] & 0x80) == 0 ? [] : new byte[head[1] & 0x7F];
        stream.ReadExactly(lengthBytes);
        var length = lengthBytes.Length == 0 ? head[1] : lengthBytes.Aggregate(0, (sum, b) => (sum << 8) + b);

        var body = new byte[length];
        stream.ReadExactly(body);
        return [.. head, .. lengthBytes, .. body];
    }

    private byte[]? Answer(byte[] request)
    {
        var message = new AsnReader(request, AsnEncodingRules.BER).ReadSequence();
        message.TryReadInt32(out var id);

        var kind = message.PeekTag();
        if (kind.HasSameClassAndValue(BindRequest))
        {
            return Message(id, BindResponse, writer => WriteResult(writer, Success));
        }

        if (kind.HasSameClassAndValue(AbandonRequest))
        {
            // gets no answer, and the library can send one for a search that is over
            return [];
        }

        return kind.HasSameClassAndValue(SearchRequest) ? Search(id, message) : null;
    }

    private byte[] Search(int id, AsnReader message)
    {
        Searches++;

        var search = message.ReadSequence(SearchRequest);
        search.ReadOctetString(); // base
        search.ReadEncodedValue(); // scope
        search.ReadEncodedValue(); // aliases
        search.TryReadInt32(out var sizeLimit);

        var page = message.HasData ? ReadPage(message.ReadSequence(Controls)) : null;
        var start = page is { Cookie.Length: > 0 } ? int.Parse(page.Cookie) : 0;
        var asked = page?.Size ?? (sizeLimit == 0 ? MostInOneAnswer : sizeLimit);
        var end = Math.Min(computers, start + Math.Min(asked, MostInOneAnswer));

        var answer = new List<byte>();
        for (var i = start; i < end; i++)
        {
            var name = $"PC{i:00000}";
            answer.AddRange(Message(id, SearchEntry, writer => WriteComputer(writer, name)));
        }

        var isCut = page is null && end < computers;
        var cookie = end < computers ? end.ToString() : "";
        answer.AddRange(Message(
            id,
            SearchDone,
            writer => WriteResult(writer, isCut ? SizeLimitExceeded : Success),
            page is null ? null : cookie));
        return [.. answer];
    }

    private static Page? ReadPage(AsnReader controls)
    {
        while (controls.HasData)
        {
            var control = controls.ReadSequence();
            if (Encoding.ASCII.GetString(control.ReadOctetString()) != PagingOid)
            {
                continue;
            }

            if (control.PeekTag().HasSameClassAndValue(Asn1Tag.Boolean))
            {
                control.ReadBoolean();
            }

            var value = new AsnReader(control.ReadOctetString(), AsnEncodingRules.BER).ReadSequence();
            value.TryReadInt32(out var size);
            return new Page(size, Encoding.ASCII.GetString(value.ReadOctetString()));
        }

        return null;
    }

    private static byte[] Message(int id, Asn1Tag kind, Action<AsnWriter> write, string? cookie = null)
    {
        var writer = new AsnWriter(AsnEncodingRules.BER);
        using (writer.PushSequence())
        {
            writer.WriteInteger(id);
            using (writer.PushSequence(kind))
            {
                write(writer);
            }

            if (cookie is not null)
            {
                WritePaging(writer, cookie);
            }
        }

        return writer.Encode();
    }

    private static void WriteResult(AsnWriter writer, int code)
    {
        writer.WriteEncodedValue([0x0A, 0x01, (byte) code]);
        WriteText(writer, "");
        WriteText(writer, "");
    }

    private static void WriteComputer(AsnWriter writer, string name)
    {
        WriteText(writer, $"CN={name},DC=contoso,DC=com");
        using (writer.PushSequence())
        using (writer.PushSequence())
        {
            WriteText(writer, "cn");
            using (writer.PushSetOf())
            {
                WriteText(writer, name);
            }
        }
    }

    private static void WritePaging(AsnWriter writer, string cookie)
    {
        var value = new AsnWriter(AsnEncodingRules.BER);
        using (value.PushSequence())
        {
            value.WriteInteger(0);
            WriteText(value, cookie);
        }

        using (writer.PushSequence(Controls))
        using (writer.PushSequence())
        {
            WriteText(writer, PagingOid);
            writer.WriteOctetString(value.Encode());
        }
    }

    private static void WriteText(AsnWriter writer, string text) => writer.WriteOctetString(Encoding.UTF8.GetBytes(text));

    private sealed record Page(int Size, string Cookie);
}
