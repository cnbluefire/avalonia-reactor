using System;
using System.Linq;
using Reactor.Declarative;
using Xunit;

namespace Reactor.Declarative.Tests;

public sealed class BoundaryTests
{
    [Fact]
    public void Declarative_Does_Not_Reference_Avalonia()
    {
        var references = typeof(Element).Assembly
            .GetReferencedAssemblies()
            .Select(name => name.Name ?? string.Empty);

        Assert.DoesNotContain(references, name =>
            name.StartsWith("Avalonia", StringComparison.OrdinalIgnoreCase));
    }
}
