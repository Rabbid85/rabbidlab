using System.Reflection;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using RabbidLab.Server;
using RabbidLab.Shared;

namespace RabbidLab.Tests;

/// <summary>what the server and the client say to each other about Windows accounts</summary>
public sealed class AccountOrderTests : AppTests
{
    [Fact]
    public void The_client_and_the_server_use_the_same_names_for_account_orders_and_answers()
    {
        var web = App.Services.GetRequiredService<IOptions<Microsoft.AspNetCore.Http.Json.JsonOptions>>().Value.SerializerOptions;
        var order = new AccountOrder
        {
            Id = "7",
            Action = AccountOrder.Create,
            Name = "kiosk",
            FullName = "Front desk",
            Description = "The kiosk",
            NewPassword = "Pass word 1",
            MustChange = true,
            NeverExpires = true,
            Add = ["Users"],
            Remove = ["Guests"],
        };
        var answer = new AccountAnswer
        {
            Id = "7",
            Ok = true,
            Error = "e",
            Warning = "w",
            Accounts =
            [
                new()
                {
                    Name = "kiosk",
                    FullName = "Front desk",
                    Description = "d",
                    Enabled = true,
                    Locked = true,
                    NeverExpires = true,
                    BuiltIn = true,
                    Groups = ["Users"],
                    LastSignIn = "2026-01-02T03:04:05Z",
                    PasswordSet = "2026-01-01T00:00:00Z",
                },
            ],
            Groups = [new() { Name = "Administrators", Sid = "S-1-5-32-544", Description = "Admins" }],
        };

        // orders go out as the server's json and are read by the client's own reader, answers the other way
        var orderRead = AsClient<AccountOrder>(JsonSerializer.Serialize(order, web));
        var answerRead = JsonSerializer.Deserialize<AccountAnswer>(FromClient(answer), web)!;

        Assert.Equal(JsonSerializer.Serialize(order, web), JsonSerializer.Serialize(orderRead, web));
        Assert.Equal(JsonSerializer.Serialize(answer, web), JsonSerializer.Serialize(answerRead, web));

        foreach (var type in new[] { typeof(AccountOrder), typeof(AccountAnswer), typeof(WindowsAccount), typeof(WindowsGroup) })
        {
            foreach (var property in type.GetProperties(BindingFlags.Public | BindingFlags.Instance))
            {
                // without [DataMember], or with another name in it, the value never arrives
                var name = web.PropertyNamingPolicy!.ConvertName(property.Name);
                Assert.Equal(name, property.GetCustomAttribute<DataMemberAttribute>()?.Name);
            }
        }
    }

    private static T AsClient<T>(string json)
    {
        using var stream = new MemoryStream(Encoding.UTF8.GetBytes(json));
        return (T) new DataContractJsonSerializer(typeof(T)).ReadObject(stream)!;
    }

    private static string FromClient<T>(T value)
    {
        using var stream = new MemoryStream();
        new DataContractJsonSerializer(typeof(T)).WriteObject(stream, value);
        return Encoding.UTF8.GetString(stream.ToArray());
    }
}
