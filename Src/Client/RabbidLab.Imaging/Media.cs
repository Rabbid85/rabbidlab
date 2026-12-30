using System.Collections.Generic;
using System.IO;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;

namespace RabbidLab.Imaging;

/// <summary>server.json on the boot media: the server's name, its addresses and the key it's trusted by</summary>
[DataContract]
internal sealed class Media
{
    [DataMember(Name = "name")]
    public string Name { get; set; } = "";

    [DataMember(Name = "key")]
    public string Key { get; set; } = "";

    [DataMember(Name = "servers")]
    public List<string> Servers { get; set; } = [];

    public static Media Read(string folder)
    {
        using var file = File.OpenRead(Path.Combine(folder, "server.json"));
        return (Media) new DataContractJsonSerializer(typeof(Media)).ReadObject(file);
    }
}
