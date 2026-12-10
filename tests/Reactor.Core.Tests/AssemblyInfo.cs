using Xunit;

// ThemeAmbient 是进程级快照状态：主题切换测试会临时改全局主题，与按颜色断言的
// 控件测试并行时会互相污染，故整程序集串行（与 Rendering.Tests 同口径）。
[assembly: CollectionBehavior(DisableTestParallelization = true)]
