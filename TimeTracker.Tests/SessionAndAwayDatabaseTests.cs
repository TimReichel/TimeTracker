using TimeTracker.Core;
using TimeTracker.Services;

namespace TimeTracker.Tests;

public sealed class SessionAndAwayDatabaseTests : IDisposable
{
    private static readonly DateOnly Today = new(2026, 9, 25);
    private static readonly DateTime Nine = Today.ToDateTime(new TimeOnly(9, 0));
    private readonly TestEnvironment _env = new(Today);

    public void Dispose() => _env.Dispose();

    [Fact]
    public void Sessions_StartExtendAndQueryByDay()
    {
        var id = _env.Database.StartSession(Nine, Nine.AddSeconds(5), "Code", "a.cs");
        _env.Database.ExtendSession(id, Nine.AddMinutes(10));
        _env.Database.StartSession(Nine.AddDays(1), Nine.AddDays(1).AddSeconds(5), "chrome", null);

        var session = Assert.Single(_env.Database.GetSessions(Today, Today));
        Assert.Equal(Nine, session.Start);
        Assert.Equal(Nine.AddMinutes(10), session.End);
        Assert.Equal("a.cs", session.WindowTitle);
        Assert.Equal(600, session.Seconds);
    }

    [Fact]
    public void SessionRecorder_ExtendsSameWindowAndStartsNewOnChangeOrGap()
    {
        var recorder = new SessionRecorder(_env.Database);
        recorder.Record(Nine.AddSeconds(5), 5, "Code", "a.cs");
        recorder.Record(Nine.AddSeconds(10), 5, "Code", "a.cs");
        recorder.Record(Nine.AddSeconds(15), 5, "Code", "b.cs");      // Titelwechsel
        recorder.Record(Nine.AddSeconds(20), 5, "Code", "b.cs");
        recorder.Record(Nine.AddMinutes(5), 5, "Code", "b.cs");       // große Lücke
        recorder.Record(Nine.AddMinutes(5).AddSeconds(5), 5, "Code", "b.cs");
        recorder.Break();
        recorder.Record(Nine.AddMinutes(5).AddSeconds(10), 5, "Code", "b.cs"); // nach Pause neu

        var sessions = _env.Database.GetSessions(Today, Today);
        Assert.Equal(4, sessions.Count);
        Assert.Equal((Nine, Nine.AddSeconds(10)), (sessions[0].Start, sessions[0].End));
        Assert.Equal((Nine.AddSeconds(10), Nine.AddSeconds(20)), (sessions[1].Start, sessions[1].End));
        Assert.Equal(Nine.AddMinutes(5).AddSeconds(-5), sessions[2].Start);
    }

    [Fact]
    public void SessionRecorder_SplitsAtMidnight()
    {
        var recorder = new SessionRecorder(_env.Database);
        var late = Today.ToDateTime(new TimeOnly(23, 59, 55));
        recorder.Record(late, 5, "Code", null);
        recorder.Record(late.AddSeconds(10), 10, "Code", null);

        Assert.Single(_env.Database.GetSessions(Today, Today));
        var next = Assert.Single(_env.Database.GetSessions(Today.AddDays(1), Today.AddDays(1)));
        Assert.Equal(Today.AddDays(1), DateOnly.FromDateTime(next.Start));
    }

    [Fact]
    public void ReassignIdle_MovesSecondsNoteAndSessions()
    {
        _env.Database.AddSeconds(CategoryMapper.IdleProcessName, 1200, Today);
        _env.Database.StartSession(Nine, Nine.AddMinutes(20), CategoryMapper.IdleProcessName, null);
        var meeting = ManualActivity.All.Single(a => a.Label == "Meeting");

        var moved = _env.Database.ReassignIdle(Nine, Nine.AddMinutes(20),
            new Dictionary<DateOnly, long> { [Today] = 1200 }, meeting.ProcessName, "Kunde A");

        Assert.Equal(1200, moved);
        var usage = _env.Database.GetUsageForDate(Today).ToDictionary(u => u.Name, u => u.Seconds);
        Assert.Equal(0, usage[CategoryMapper.IdleProcessName]);
        Assert.Equal(1200, usage[meeting.ProcessName]);
        Assert.Equal("Kunde A", Assert.Single(_env.Database.GetTitlesForProcess(meeting.ProcessName, Today, Today)).WindowTitle);
        var session = Assert.Single(_env.Database.GetSessions(Today, Today));
        Assert.Equal(meeting.ProcessName, session.ProcessName);
        Assert.Equal("Kunde A", session.WindowTitle);
    }

    [Fact]
    public void ReassignIdle_NeverMovesMoreThanWasIdle()
    {
        _env.Database.AddSeconds(CategoryMapper.IdleProcessName, 100, Today);

        var moved = _env.Database.ReassignIdle(Nine, Nine.AddHours(1),
            new Dictionary<DateOnly, long> { [Today] = 3600, [Today.AddDays(-1)] = 50 }, "Telefonat (nachgetragen)", null);

        Assert.Equal(100, moved);
        Assert.Empty(_env.Database.GetTitlesForProcess("Telefonat (nachgetragen)", Today, Today));
    }

    [Fact]
    public void ManualActivities_CountAsActiveWithTheirCategory()
    {
        var call = ManualActivity.All.Single(a => a.Label == "Telefonat");
        _env.Database.AddSeconds(call.ProcessName, 600, Today);
        _env.Database.AddSeconds(CategoryMapper.MeetingProcessName, 300, Today);

        var categories = _env.Statistics.GetCategories(Today, Today);

        Assert.Equal(900, categories.Single(c => c.Name == "Kommunikation").Seconds);
        Assert.Equal(900, _env.Statistics.GetDailyTotals(Today, Today).Single().ActiveSeconds);
    }

    [Fact]
    public void DeleteDataOlderThan_AlsoRemovesSessions()
    {
        _env.Database.StartSession(Nine.AddDays(-10), Nine.AddDays(-10).AddMinutes(1), "Code", null);
        _env.Database.StartSession(Nine, Nine.AddMinutes(1), "Code", null);

        _env.Database.DeleteDataOlderThan(Today.AddDays(-5));

        Assert.Empty(_env.Database.GetSessions(Today.AddDays(-10), Today.AddDays(-10)));
        Assert.Single(_env.Database.GetSessions(Today, Today));
    }
}
