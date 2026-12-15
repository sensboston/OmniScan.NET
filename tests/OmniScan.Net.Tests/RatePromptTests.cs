using System.IO;
using OmniScan.Net.Core;

namespace OmniScan.Net.Tests;

public sealed class RatePromptTests
{
    [Fact]
    public void FifthRunWithSavedScans_Asks()
    {
        AppSettings settings = new();
        for (int run = 1; run < RatePrompt.Runs; run++)
            Assert.False(new RatePrompt(settings).NoteSaved());

        Assert.True(new RatePrompt(settings).NoteSaved());
        Assert.Equal(RatePrompt.Runs, settings.SavedRuns);
    }

    [Fact]
    public void ManySavesInOneRun_CountOnce()
    {
        AppSettings settings = new();
        RatePrompt prompt = new(settings);
        for (int i = 0; i < 20; i++)
            Assert.False(prompt.NoteSaved());

        Assert.Equal(1, settings.SavedRuns);
    }

    [Fact]
    public void Asked_NeverAgain()
    {
        AppSettings settings = new() { SavedRuns = RatePrompt.Runs - 1 };
        RatePrompt prompt = new(settings);
        Assert.True(prompt.NoteSaved());
        prompt.MarkAsked();

        Assert.False(prompt.NoteSaved());
        Assert.False(new RatePrompt(settings).NoteSaved());
    }

    [Fact]
    public void PutOff_AsksAgainLaterInTheSameRun()
    {
        // Another card was up: the question waits for the next save.
        AppSettings settings = new() { SavedRuns = RatePrompt.Runs - 1 };
        RatePrompt prompt = new(settings);

        Assert.True(prompt.NoteSaved());
        Assert.True(prompt.NoteSaved());
        Assert.Equal(RatePrompt.Runs, settings.SavedRuns);
    }

    [Fact]
    public void Settings_KeepCountAndMark_AndLeaveThemOutUntilUsed()
    {
        using TempFolder temp = new();
        SettingsStore store = new(Path.Combine(temp.Path, "OmniScan.ini"));

        store.Save(new AppSettings());
        string untouched = File.ReadAllText(store.Path);
        Assert.DoesNotContain("SavedRuns", untouched);
        Assert.DoesNotContain("RatingAsked", untouched);

        store.Save(new AppSettings { SavedRuns = 3, RatingAsked = true });
        AppSettings loaded = store.Load();
        Assert.Equal(3, loaded.SavedRuns);
        Assert.True(loaded.RatingAsked);
    }
}
