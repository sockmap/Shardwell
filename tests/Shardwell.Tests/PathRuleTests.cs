using Shardwell.Core;
using Shardwell.Core.Paths;

namespace Shardwell.Tests;

public sealed class PathRuleTests
{
    [Theory]
    [InlineData("")]
    [InlineData(".")]
    [InlineData("..")]
    [InlineData("a/b")]
    [InlineData("a\0b")]
    public void Unsafe_names_are_never_stored(string name) => Assert.False(NameRules.IsStorable(name));

    [Fact]
    public void Broken_unicode_names_are_never_stored()
    {
        foreach (var name in new[] { "\ud800broken", "broken\ud83d", "broken\udc00", "\udc00\ud800" })
        {
            Assert.False(NameRules.IsStorable(name));
        }
    }

    [Theory]
    [InlineData("a\\b")]
    [InlineData("..\\up")]
    [InlineData("C:")]
    [InlineData("file.txt:stream")]
    [InlineData("CON")]
    [InlineData("nul.txt")]
    [InlineData("com1.log")]
    [InlineData("COM¹")]
    [InlineData("NUL .txt")]
    [InlineData("trailing.")]
    [InlineData("trailing ")]
    [InlineData("a\tb")]
    [InlineData("what?")]
    public void Names_windows_would_reinterpret_are_rejected(string name) => Assert.False(NameRules.IsValidOnWindows(name));

    [Theory]
    [InlineData("report.txt")]
    [InlineData(".gitignore")]
    [InlineData("...a")]
    [InlineData("CONTROL")]
    [InlineData("日本語 😀.txt")]
    [InlineData(" leading")]
    public void Ordinary_names_are_accepted(string name)
    {
        Assert.True(NameRules.IsStorable(name));
        Assert.True(NameRules.IsValidOnWindows(name));
    }

    [Theory]
    [InlineData("sibling", 0)]
    [InlineData("./sibling", 0)]
    [InlineData("folder/file", 0)]
    [InlineData("../other", 1)]
    [InlineData("..\\..\\other", 2)]
    public void Links_that_stay_inside_are_accepted(string target, int depth) => Assert.True(LinkRules.StaysInside(target, depth));

    [Theory]
    [InlineData("", 3)]
    [InlineData("..", 0)]
    [InlineData("../other", 0)]
    [InlineData("../../other", 1)]
    [InlineData("folder/../../other", 1)]
    [InlineData("folder/../other", 3)]
    [InlineData("/etc/passwd", 5)]
    [InlineData("\\Windows", 5)]
    [InlineData("C:\\Windows", 5)]
    [InlineData("C:relative", 5)]
    [InlineData("\\\\server\\share", 5)]
    [InlineData("\\\\?\\C:\\Windows", 5)]
    public void Links_that_could_leave_are_rejected(string target, int depth) => Assert.False(LinkRules.StaysInside(target, depth));

    [Theory]
    [InlineData("*.tmp", "x.tmp", "deep/x.tmp", true)]
    [InlineData("*.tmp", "x.tmpl", "x.tmpl", false)]
    [InlineData("node_modules", "node_modules", "app/node_modules", true)]
    [InlineData("build/*.log", "a.log", "build/a.log", true)]
    [InlineData("build/*.log", "a.log", "build/deep/a.log", false)]
    [InlineData("build/**", "a.log", "build/deep/a.log", true)]
    [InlineData("**/cache/*", "x", "a/b/cache/x", true)]
    [InlineData("**/cache/*", "x", "cache/x", true)]
    [InlineData("a?c", "abc", "abc", true)]
    [InlineData("a.c", "abc", "abc", false)]
    [InlineData("build\\out", "out", "build/out", true)]
    public void Exclude_patterns_match_names_and_paths(string pattern, string name, string path, bool expected) =>
        Assert.Equal(expected, new ExcludeRules([pattern]).Matches(name, path));

    [Theory]
    [InlineData("")]
    [InlineData("/")]
    public void Empty_exclude_patterns_are_rejected(string pattern) =>
        Assert.Throws<ShardwellException>(() => new ExcludeRules([pattern]));

    [Theory]
    [InlineData("../secret")]
    [InlineData("a/../../b")]
    [InlineData("a\\..\\b")]
    public void Snapshot_paths_cannot_climb(string path) => Assert.Throws<ShardwellException>(() => SnapshotPath.Split(path));
}
