using System.Text.Json;
using MaiPlay.Core;

namespace MaiPlay.Tests;

public sealed class GameplayHarnessTests
{
    [Fact]
    public void ExportedHandsReproduceEveryJudgementAndMotionReport()
    {
        using var output = new TemporaryDirectory();
        var sample = TestFiles.Sample("HandReplay");
        Assert.Equal(0, GameplayHarness.Main(["--plan", sample, output.Path]));
        var plan = Read(output.Path, "results.json");
        Assert.True(plan.GetProperty("isSolved").GetBoolean());
        Assert.Equal(14, plan.GetProperty("criticalPerfectCount").GetInt32());
        Assert.Equal(42, plan.GetProperty("dxScore").GetInt32());

        var hands = Path.Combine(output.Path, "hands.json");
        var replay = Path.Combine(output.Path, "replay.json");
        Assert.Equal(0, GameplayHarness.Main([sample, hands, replay]));
        var chart = Assert.Single(Read(output.Path, "replay.json").EnumerateArray());
        var events = chart.GetProperty("Events").EnumerateArray().Where(e => e.GetProperty("Kind").GetString() == "Perfect");
        Assert.Equal(plan.GetProperty("results").EnumerateArray().Select(e => (e.GetProperty("id").GetInt32(), e.GetProperty("grade").GetString())),
            events.Select(e => (e.GetProperty("NoteId").GetInt32(), e.GetProperty("Grade").GetString())));
        Assert.Equal(42, chart.GetProperty("DXScore").GetInt32());
        var movement = plan.GetProperty("diagnostics").GetProperty("movement");
        var measured = new HumanMotionModel().Analyze(InputLog.Load(hands).Hands);
        Assert.True(measured.SatisfiesMotionConstraints);
        Assert.Equal(measured.PeakSpeedMillimetersPerSecond, movement.GetProperty("peakSpeedMillimetersPerSecond").GetDouble(), 6);
    }

    [Theory]
    [InlineData("6", "难度 6")]
    [InlineData("8", "难度编号须为 1～7")]
    public void InvalidOrMissingDifficultyReturnsAnErrorAndWritesTheReason(string level, string reason)
    {
        using var output = new TemporaryDirectory();
        Assert.Equal(1, GameplayHarness.Main(["--plan-human", TestFiles.Sample("HandReplay"), output.Path, level]));
        Assert.Contains(reason, Read(output.Path, "failure.json").GetProperty("error").GetString());
    }

    [Fact]
    public void GeneratedSamplesAreSiblingsAndTheirSavedInputsReproduceTheReports()
    {
        using var output = new TemporaryDirectory();
        var replay = Path.Combine(output.Path, "HandReplay") + Path.DirectorySeparatorChar;
        var reports = Path.Combine(output.Path, "reports");
        Assert.Equal(0, HandReplaySamples.Write(replay, TestFiles.Sample("HandReplay"), reports));
        foreach (var (sample, validation) in new[] { ("HandReplay", "human-planner-validation"), ("HandTechniques", "hand-techniques-validation") })
        {
            var path = Path.Combine(output.Path, sample);
            var chart = Assert.Single(SimaiParser.LoadSong(path).Charts);
            var log = InputLog.Load(Path.Combine(path, "hands.json"));
            var report = Read(Path.Combine(reports, validation), "sample-results.json");
            Assert.Equal(chart.Title, report.GetProperty("title").GetString());
            Assert.Equal(14, report.GetProperty("completed").GetInt32());
            Assert.Equal(0, report.GetProperty("missed").GetInt32());
            Assert.Equal(log.Events.Count, report.GetProperty("inputEvents").GetInt32());
            PlanAssert.CriticalPerfectReplay(chart, log.Hands);
        }
        var extra = Read(Path.Combine(reports, "human-planner-validation"), "official-expert-hands.results.json");
        Assert.Equal(14, extra.GetProperty("completed").GetInt32());
    }

    [Fact]
    public void BatchSeparatesDisplayLevelsFromConstantsAndKeepsScoreAndMotionResults()
    {
        using var directory = new TemporaryDirectory();
        var root = Path.Combine(directory.Path, "charts");
        WriteSong(root, "21_Test/Numeric", "11.6");
        WriteSong(root, "21_Test/Display", "12+");
        var output = Path.Combine(directory.Path, "report");
        Assert.Equal(0, GameplayHarness.Main(["--batch", "5", root, output]));
        var summary = Read(output, "summary.json");
        Assert.Equal(5, summary.GetProperty("difficulty").GetInt32());
        foreach (var name in new[] { "dxScoreMaxCount", "motionInspected", "executable", "solved" })
            Assert.Equal(2, summary.GetProperty(name).GetInt32());
        Assert.Equal(0, summary.GetProperty("physicalViolations").GetInt32());
        Assert.Equal(0, summary.GetProperty("nonCriticalPerfectCount").GetInt32());
        Assert.Equal(1, summary.GetProperty("ratingExcluded").GetInt32());
        Assert.Equal(250, summary.GetProperty("totalRating").GetInt32());
        foreach (var chart in summary.GetProperty("charts").EnumerateArray())
        {
            Assert.Equal("dx-score-max", chart.GetProperty("status").GetString());
            Assert.Equal(2, chart.GetProperty("notes").GetInt32());
            Assert.Equal(2, chart.GetProperty("criticalPerfectCount").GetInt32());
            Assert.Equal(0, chart.GetProperty("perfectCount").GetInt32());
            Assert.Equal(100, chart.GetProperty("achievement").GetDecimal());
            Assert.Equal(6, chart.GetProperty("dxScore").GetInt32());
            foreach (var name in new[] { "isAp", "isApPlus", "isDxScoreMax", "isExecutable", "isSolved" })
                Assert.True(chart.GetProperty(name).GetBoolean());
            foreach (var name in new[] { "collisions", "collisionSeconds", "speedLimitViolations", "continuousConnections",
                "relayConnections", "sameHandBreaks", "sameHandContactGapSeconds", "unassignedConnections" })
            {
                Assert.Equal(0, chart.GetProperty(name).GetDouble());
                Assert.Equal(0, summary.GetProperty(name).GetDouble());
            }
            var file = Path.ChangeExtension(chart.GetProperty("path").GetString()!, ".json");
            var individual = Read(output, file);
            Assert.True(JsonElement.DeepEquals(chart, individual.GetProperty("report")));
            var rating = individual.GetProperty("rating");
            if (chart.GetProperty("level").GetString() == "12+") Assert.Equal(JsonValueKind.Null, rating.ValueKind);
            else Assert.Equal(250, rating.GetInt32());
        }
    }

    [Fact]
    public void BatchRetryUsesFullLibraryVersionsAndDoesNotCountFailuresAsInspected()
    {
        using var directory = new TemporaryDirectory();
        var root = Path.Combine(directory.Path, "charts");
        foreach (var version in new[] { 21, 22, 23 }) WriteSong(root, $"{version}_Test", "11.6");
        var file = Path.Combine(root, "21_Test", "maidata.txt");
        File.WriteAllText(file, "&inote_5=(120)invalid,E");
        var output = Path.Combine(directory.Path, "report");
        Assert.Equal(2, GameplayHarness.Main(["--batch", "5", root, output]));
        var summary = Read(output, "summary.json");
        Assert.Equal(1, summary.GetProperty("errors").GetInt32());
        Assert.Equal(2, summary.GetProperty("motionInspected").GetInt32());

        WriteSong(root, "21_Test", "11.6");
        var retry = Path.Combine(directory.Path, "retry");
        Assert.Equal(0, GameplayHarness.Main(["--batch-human", "5", root, retry, Path.Combine(output, "summary.json")]));
        var subset = Read(retry, "summary.json");
        Assert.Equal("retry-subset", subset.GetProperty("ratingScope").GetString());
        Assert.Equal(1, subset.GetProperty("files").GetInt32());
        Assert.Equal(250, subset.GetProperty("best50").GetProperty("oldTotal").GetInt32());
    }

    private static JsonElement Read(string directory, string file) =>
        JsonSerializer.Deserialize<JsonElement>(File.ReadAllText(Path.Combine(directory, file)));

    private static void WriteSong(string root, string relative, string level)
    {
        var song = Directory.CreateDirectory(Path.Combine(root, relative));
        File.WriteAllText(Path.Combine(song.FullName, "maidata.txt"),
            $"&title=Batch\n&first=1\n&lv_5={level}\n&inote_5=(120){{4}}1,8,E\n");
    }
}
