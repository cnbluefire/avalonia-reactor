using System;
using System.IO;
using Reactor.Core;
using Xunit;

namespace Reactor.Core.Tests;

/// <summary>分层诊断系统：模板延迟渲染、area/级别过滤、节流、旧门面兼容与环境变量启用。</summary>
public sealed class DiagTests
{
    static string TempPath() =>
        Path.Combine(Path.GetTempPath(), "reactor-diag-test-" + Guid.NewGuid().ToString("N") + ".log");

    static string ReadAndClean(string path)
    {
        Diag.Disable();
        var text = File.Exists(path) ? File.ReadAllText(path) : "";
        if (File.Exists(path))
            File.Delete(path);
        return text;
    }

    [Fact]
    public void Template_Renders_Named_Args_Duplicates_Formats_And_Escapes()
    {
        var path = TempPath();
        try
        {
            Diag.Enable(path, new[] { "layout" }, DiagLevel.Info);
            Diag.Layout.LogInfo("value={N} f={X:F1} dup={N} esc={{{N}}}", 42, 1.26);
            var text = ReadAndClean(path);
            Assert.Contains("[layout] [INF] value=42 f=1.3 dup=42 esc={42}", text);
        }
        finally
        {
            Diag.Disable();
        }
    }

    [Fact]
    public void Disabled_Area_Writes_Nothing()
    {
        var path = TempPath();
        try
        {
            Diag.Enable(path, new[] { "layout" }, DiagLevel.Verbose);
            Diag.Popup.LogInfo("popup-marker-should-not-appear");
            Diag.Layout.LogInfo("layout-marker-present");
            var text = ReadAndClean(path);
            Assert.DoesNotContain("popup-marker-should-not-appear", text);
            Assert.Contains("layout-marker-present", text);
        }
        finally
        {
            Diag.Disable();
        }
    }

    [Fact]
    public void Level_Filter_Suppresses_Below_Threshold()
    {
        var path = TempPath();
        try
        {
            Diag.Enable(path, new[] { "layout" }, DiagLevel.Warn);
            Diag.Layout.LogInfo("info-suppressed");
            Diag.Layout.LogVerbose("verbose-suppressed");
            Diag.Layout.LogWarn("warn-present");
            var text = ReadAndClean(path);
            Assert.DoesNotContain("info-suppressed", text);
            Assert.DoesNotContain("verbose-suppressed", text);
            Assert.Contains("[WRN] warn-present", text);
        }
        finally
        {
            Diag.Disable();
        }
    }

    [Fact]
    public void Throttled_Log_Emits_Once_Per_Window()
    {
        var path = TempPath();
        try
        {
            Diag.Enable(path, new[] { "layout" }, DiagLevel.Info);
            Diag.Layout.LogThrottled(DiagLevel.Info, "k1", 60_000, "throttled-once");
            Diag.Layout.LogThrottled(DiagLevel.Info, "k1", 60_000, "throttled-once");
            Diag.Layout.LogThrottled(DiagLevel.Info, "k2", 60_000, "throttled-other-key");
            var text = ReadAndClean(path);
            Assert.Equal(1, text.Split("throttled-once").Length - 1);
            Assert.Contains("throttled-other-key", text);
        }
        finally
        {
            Diag.Disable();
        }
    }

    [Fact]
    public void Legacy_ScrollDiagnostics_Shim_Still_Works()
    {
        var path = TempPath();
        try
        {
            ScrollDiagnostics.Enable(path);
            Assert.True(ScrollDiagnostics.Enabled);
            ScrollDiagnostics.Log("legacy-marker-line");
            ScrollDiagnostics.NoteInvalidation("SomeNode", 7);
            var summary = ScrollDiagnostics.DrainInvalidationSummary();
            Assert.Contains("SomeNode:7=1", summary);
            var text = ReadAndClean(path);
            Assert.Contains("legacy-marker-line", text);
        }
        finally
        {
            Diag.Disable();
        }
    }

    [Fact]
    public void Enable_From_Environment_Parses_Areas_And_Level()
    {
        var path = TempPath();
        var oldDiag = Environment.GetEnvironmentVariable("REACTOR_DIAG");
        var oldLevel = Environment.GetEnvironmentVariable("REACTOR_DIAG_LEVEL");
        var oldLegacy = Environment.GetEnvironmentVariable("REACTOR_SCROLL_DIAG");
        try
        {
            Environment.SetEnvironmentVariable("REACTOR_DIAG", "layout,popup");
            Environment.SetEnvironmentVariable("REACTOR_DIAG_LEVEL", "verbose");
            Environment.SetEnvironmentVariable("REACTOR_SCROLL_DIAG", null);

            Assert.True(Diag.EnableFromEnvironment(path));
            Assert.True(Diag.Layout.Enabled);
            Assert.True(Diag.Popup.Enabled);
            Assert.False(Diag.Scroll.Enabled);
            Assert.True(Diag.Layout.IsEnabled(DiagLevel.Verbose));

            Diag.Popup.LogVerbose("env-popup-verbose");
            var text = ReadAndClean(path);
            Assert.Contains("env-popup-verbose", text);
        }
        finally
        {
            Diag.Disable();
            Environment.SetEnvironmentVariable("REACTOR_DIAG", oldDiag);
            Environment.SetEnvironmentVariable("REACTOR_DIAG_LEVEL", oldLevel);
            Environment.SetEnvironmentVariable("REACTOR_SCROLL_DIAG", oldLegacy);
        }
    }
}
