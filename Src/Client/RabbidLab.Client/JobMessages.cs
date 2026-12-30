using System.Collections.Generic;
using System.Runtime.Serialization;

namespace RabbidLab.Client;

[DataContract]
internal sealed class JobsAnswer
{
    [DataMember(Name = "jobs")]
    public List<TakenJob>? Jobs { get; set; }
}

[DataContract]
internal sealed class TakenJob
{
    [DataMember(Name = "id")]
    public string Id { get; set; } = "";

    [DataMember(Name = "steps")]
    public List<TakenStep>? Steps { get; set; }
}

[DataContract]
internal sealed class TakenStep
{
    /// <summary>powershell or cmd</summary>
    [DataMember(Name = "language")]
    public string? Language { get; set; }

    [DataMember(Name = "text")]
    public string? Text { get; set; }

    /// <summary>its time limit</summary>
    [DataMember(Name = "minutes")]
    public int Minutes { get; set; }

    /// <summary>the next steps run even when this one fails</summary>
    [DataMember(Name = "goOn")]
    public bool GoOn { get; set; }
}

[DataContract]
internal sealed class JobReport
{
    [DataMember(Name = "id")]
    public string Id { get; set; } = "";

    [DataMember(Name = "refused")]
    public bool Refused { get; set; }

    [DataMember(Name = "problem", EmitDefaultValue = false)]
    public string? Problem { get; set; }

    [DataMember(Name = "steps")]
    public List<StepReport> Steps { get; set; } = new();
}

[DataContract]
internal sealed class StepReport
{
    /// <summary>null when it never started, or was stopped</summary>
    [DataMember(Name = "exit")]
    public int? Exit { get; set; }

    [DataMember(Name = "output")]
    public string Output { get; set; } = "";

    [DataMember(Name = "seconds")]
    public double Seconds { get; set; }

    [DataMember(Name = "timedOut")]
    public bool TimedOut { get; set; }
}
