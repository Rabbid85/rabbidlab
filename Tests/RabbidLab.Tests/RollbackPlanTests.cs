using RabbidLab.Client;

namespace RabbidLab.Tests;

public sealed class RollbackPlanTests
{
    private static readonly DateTime Start = new(2026, 12, 25, 12, 0, 0, DateTimeKind.Utc);

    private static RollbackState State(bool back = false) =>
        new()
        {
            From = "1.1.569",
            To = "1.1.570",
            Folder = @"C:\Program Files\Rabbid Lab Client",
            Server = "https://lab.contoso.com:8420",
            Fingerprint = "AB12",
            Made = Start,
            Back = back,
        };

    private static RollbackView At(
        int minutes,
        string? installed = "1.1.570.0",
        bool running = true,
        bool reachable = true,
        bool service = true,
        bool unlocked = false,
        bool installing = false) =>
        new()
        {
            Now = Start.AddMinutes(minutes),
            Installed = installed,
            Service = service,
            Running = running,
            Reachable = () => reachable,
            Unlocked = unlocked,
            Installing = installing,
        };

    // Runs the task as Windows does, every 5 minutes, until it does something other than wait and count. The minute it happened, or null.
    private static (RollbackStep Step, int Minute)? RunUntil(
        Func<int, RollbackView> view,
        int minutes = 24 * 60,
        RollbackState? state = null)
    {
        state ??= State();
        for (var minute = RollbackPlan.EveryMinutes; minute <= minutes; minute += RollbackPlan.EveryMinutes)
        {
            var found = view(minute);
            var step = RollbackPlan.Next(state, found);
            if (step == RollbackStep.Count)
            {
                state.Looks++;
                state.Looked = found.Now;
            }
            else if (step != RollbackStep.Wait)
            {
                return (step, minute);
            }
        }

        return null;
    }

    [Fact]
    public void A_client_that_runs_but_never_checks_in_is_rolled_back_after_20_minutes() =>
        Assert.Equal((RollbackStep.RollBack, 20), RunUntil(m => At(m)));

    [Fact]
    public void A_client_that_will_not_start_is_rolled_back_even_with_the_server_off() =>
        Assert.Equal((RollbackStep.RollBack, 20), RunUntil(m => At(m, running: false, reachable: false)));

    [Fact]
    public void A_client_the_update_removed_is_put_back()
    {
        // 1.1.444: the old client was removed and the new one never installed.
        Assert.Equal((RollbackStep.RollBack, 20), RunUntil(m => At(m, installed: null, running: false, service: false, reachable: false)));

        // Its program file had no version.
        Assert.Equal((RollbackStep.RollBack, 20), RunUntil(m => At(m, installed: "0.0.0", running: false)));
    }

    [Fact]
    public void A_server_that_is_off_never_rolls_a_client_back()
    {
        Assert.Null(RunUntil(m => At(m, reachable: false), minutes: 7 * 24 * 60));

        // Counting starts again where it was once the server answers.
        Assert.Equal((RollbackStep.RollBack, 620), RunUntil(m => At(m, reachable: m > 600)));
    }

    [Fact]
    public void An_uninstall_on_purpose_is_left_alone()
    {
        Assert.Equal((RollbackStep.Done, 5), RunUntil(m => At(m, installed: null, running: false, service: false, unlocked: true)));

        // Unlocked, but the client is still there and broken: that one is put back.
        Assert.Equal((RollbackStep.RollBack, 20), RunUntil(m => At(m, running: false, unlocked: true)));
    }

    [Fact]
    public void It_waits_for_the_installer_but_not_for_one_that_hangs()
    {
        Assert.Equal((RollbackStep.RollBack, 45), RunUntil(m => At(m, installing: m < 30)));
        Assert.Equal((RollbackStep.RollBack, 75), RunUntil(m => At(m, installing: true)));
    }

    [Fact]
    public void An_install_that_failed_leaves_the_client_that_was_there()
    {
        Assert.Equal((RollbackStep.Done, 60), RunUntil(m => At(m, installed: "1.1.569")));
        Assert.Equal((RollbackStep.RollBack, 10), RunUntil(m => At(m, installed: "1.1.569", running: false)));
    }

    [Fact]
    public void A_newer_client_installed_by_hand_is_kept() =>
        Assert.Equal((RollbackStep.Done, 5), RunUntil(m => At(m, installed: "1.1.571")));

    [Fact]
    public void A_rollback_cut_short_is_done_again_until_the_previous_client_runs()
    {
        Assert.Equal(RollbackStep.RollBack, RollbackPlan.Next(State(back: true), At(20)));
        Assert.Equal(RollbackStep.RollBack, RollbackPlan.Next(State(back: true), At(20, installed: "1.1.569", running: false)));
        Assert.Equal(RollbackStep.Wait, RollbackPlan.Next(State(back: true), At(20, installed: "1.1.569")));
    }

    [Fact]
    public void Looks_right_after_each_other_count_once()
    {
        var state = State();
        (state.Looks, state.Looked) = (3, Start.AddMinutes(15));
        Assert.Equal(RollbackStep.Wait, RollbackPlan.Next(state, At(16)));
        Assert.Equal(RollbackStep.RollBack, RollbackPlan.Next(state, At(20)));

        // The clock was set back.
        Assert.Equal(RollbackStep.RollBack, RollbackPlan.Next(state, At(-600)));
    }

    [Fact]
    public void Only_the_client_the_update_was_about_confirms_it()
    {
        Assert.True(RollbackPlan.Settles(State(), "1.1.570", Start.AddMinutes(6)));
        Assert.True(RollbackPlan.Settles(State(), "1.1.571", Start.AddMinutes(6)));

        // Still the previous one, with the installer about to start.
        Assert.False(RollbackPlan.Settles(State(), "1.1.569", Start.AddMinutes(6)));
        Assert.True(RollbackPlan.Settles(State(), "1.1.569", Start.AddMinutes(61)));
        Assert.True(RollbackPlan.Settles(State(back: true), "1.1.569", Start.AddMinutes(20)));
    }

    [Fact]
    public void One_check_in_is_not_proof()
    {
        var proof = new CheckInProof();
        Assert.False(proof.Add(true, TimeSpan.FromMinutes(1)));
        Assert.False(proof.Add(false, TimeSpan.FromMinutes(3)));
        Assert.False(proof.Add(true, TimeSpan.FromMinutes(6)));
        Assert.True(proof.Add(true, TimeSpan.FromMinutes(11)));
    }

    // A check-in every 5 minutes confirms the update before the task would roll it back.
    [Fact]
    public void A_working_client_is_confirmed_before_the_rollback()
    {
        var proof = new CheckInProof();
        var up = Enumerable.Range(0, 10).Select(i => i * 5).First(m => proof.Add(true, TimeSpan.FromMinutes(m)));
        Assert.True(up < RollbackPlan.EveryMinutes * RollbackPlan.Looks, $"Confirmed after {up} minutes.");
    }

    [Fact]
    public void What_is_kept_reads_back_the_same_and_half_a_file_does_not()
    {
        var state = State(back: true);
        (state.Looks, state.Looked) = (2, Start.AddMinutes(10));
        var read = RollbackState.Parse(state.ToString())!;
        Assert.Equal(state.ToString(), read.ToString());
        Assert.Equal(
            (state.Folder, state.Server, state.Made, state.Looked, 2, true),
            (read.Folder, read.Server, read.Made, read.Looked, read.Looks, read.Back));
        Assert.Null(RollbackState.Parse("from=1.1.569\r\nto="));
        Assert.Null(RollbackState.Parse(""));
    }
}
