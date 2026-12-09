using System.Threading.Tasks;
using Reactor.Core;
using Xunit;

namespace Reactor.Core.Tests;

public sealed class AnimationAmbientTests
{
    [Fact]
    public void Scope_Sets_Current_And_Restores()
    {
        var outer = new TweenSpec<float>(100);
        var inner = new TweenSpec<float>(200);

        Assert.Null(AnimationAmbient.Current);

        AnimationAmbient.WithAnimation(outer, () =>
        {
            Assert.Same(outer, AnimationAmbient.Current);

            AnimationAmbient.WithAnimation(inner, () =>
                Assert.Same(inner, AnimationAmbient.Current));

            Assert.Same(outer, AnimationAmbient.Current);
        });

        Assert.Null(AnimationAmbient.Current);
    }

    [Fact]
    public async Task Async_Scope_Flows_Across_Awaits()
    {
        var spec = new TweenSpec<float>(150);

        await AnimationAmbient.WithAnimationAsync(spec, async () =>
        {
            await Task.Yield();
            Assert.Same(spec, AnimationAmbient.Current);
        });

        Assert.Null(AnimationAmbient.Current);
    }
}
