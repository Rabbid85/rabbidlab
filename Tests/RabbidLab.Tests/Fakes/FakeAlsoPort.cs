using RabbidLab.Server;

namespace RabbidLab.Tests;

public sealed class FakeAlsoPort : IAlsoPort
{
    public bool On { get; set; }

    public List<string> Asked { get; } = [];

    public void Want(bool on)
    {
        On = on;
        Asked.Add(on ? "on" : "off");
    }

    public bool Restart()
    {
        Asked.Add("restart");
        return true;
    }
}
