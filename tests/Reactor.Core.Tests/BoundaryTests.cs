using System;
using System.Linq;
using Reactor.Core;
using Xunit;

namespace Reactor.Core.Tests;

public sealed class BoundaryTests
{
    [Fact]
    public void Core_Does_Not_Reference_Avalonia()
    {
        var references = typeof(Node).Assembly
            .GetReferencedAssemblies()
            .Select(name => name.Name ?? string.Empty);

        Assert.DoesNotContain(references, name =>
            name.StartsWith("Avalonia", StringComparison.OrdinalIgnoreCase));
    }
}
