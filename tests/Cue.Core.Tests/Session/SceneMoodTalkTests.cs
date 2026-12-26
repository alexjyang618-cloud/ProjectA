using Cue.Core.Session;

namespace Cue.Core.Tests.Session;

public sealed class SceneMoodTalkTests
{
    private readonly FakeScenes scenes = new() { Known = ["Thesis", "Wind down", "Focus"], Current = "Focus" };
    private readonly VirtualTime time = new();
    private Step? One(string words) => new Router(() => ["Focus", "Clock"], scenes, new RecentTalk(time), time).Match(words, null)?.Steps[0];

    [Theory]
    [InlineData("What does wind down change?", "Wind down")]
    [InlineData("what does my thesis scene do", "Thesis")]
    [InlineData("what does this scene change", "Focus")]
    public void AskedWhatASceneChanges(string words, string name)
    {
        scenes.Moods[name] = "told";
        Assert.Equal(new Step.Say("told"), One(words));
    }

    [Theory]
    [InlineData("this scene should not change the volume", "Focus", "volume off")]
    [InlineData("Wind down shouldn't change the volume.", "Wind down", "volume off")]
    [InlineData("wind down should never touch dark mode", "Wind down", "dark leave")]
    [InlineData("the thesis scene should stop playing music", "Thesis", "music off")]
    [InlineData("don't let wind down change anything", "Wind down", "off")]
    [InlineData("stop wind down from changing the volume", "Wind down", "volume off")]
    [InlineData("wind down should set the volume to thirty percent", "Wind down", "volume 30")]
    [InlineData("the thesis scene should use dark mode", "Thesis", "dark on")]
    public void ToldWhatASceneShallLeaveAlone(string words, string name, string part) => Assert.Equal(new Step.Scene(SceneAct.Mood, name, part), One(words));

    [Theory]
    [InlineData("bring back the old version of my thesis scene", "Thesis")]
    [InlineData("go back to the previous version of thesis", "Thesis")]
    [InlineData("undo the last change to the thesis scene", "Thesis")]
    public void ToldToBringBackTheVersionBefore(string words, string name) => Assert.Equal(new Step.Scene(SceneAct.Back, name), One(words));

    [Theory]
    [InlineData("what does photosynthesis change")]
    [InlineData("this should not change the volume of the box")]
    [InlineData("excel should not change the colours")]
    [InlineData("bring back the old version of the contract")]
    [InlineData("undo the changes to the thesis")]
    [InlineData("what does focus do")]
    public void WhatIsNotAboutASceneGoesToClaude(string words) => Assert.Null(One(words));
}
