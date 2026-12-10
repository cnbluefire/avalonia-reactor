using System;
using System.Collections.Generic;
using System.Linq;
using Reactor.Core;
using Xunit;

namespace Reactor.Core.Tests;

/// <summary>
/// 新约定边界（单库合并后）：Core 命名空间可使用 Avalonia.Base 的原语
/// （CompositionVisual/Media/动画类型），但不得使用 Avalonia.Controls 的控件类型。
/// </summary>
public sealed class BoundaryTests
{
    [Fact]
    public void Core_Types_Do_Not_Use_Avalonia_Controls()
    {
        var offenders = new List<string>();
        foreach (var type in typeof(Node).Assembly.GetTypes())
        {
            if (type.Namespace is null ||
                !(type.Namespace == "Reactor.Core" || type.Namespace.StartsWith("Reactor.Core.", StringComparison.Ordinal)))
                continue;

            CheckType(type.BaseType, type, offenders);
            foreach (var iface in type.GetInterfaces())
                CheckType(iface, type, offenders);
            foreach (var field in type.GetFields(
                         System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic |
                         System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Static))
                CheckType(field.FieldType, type, offenders);
            foreach (var property in type.GetProperties(
                         System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic |
                         System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Static))
                CheckType(property.PropertyType, type, offenders);
            foreach (var method in type.GetMethods(
                         System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic |
                         System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Static |
                         System.Reflection.BindingFlags.DeclaredOnly))
            {
                CheckType(method.ReturnType, type, offenders);
                foreach (var parameter in method.GetParameters())
                    CheckType(parameter.ParameterType, type, offenders);
            }
        }

        Assert.Empty(offenders);
    }

    static void CheckType(Type? referenced, Type owner, List<string> offenders)
    {
        if (referenced is null)
            return;

        if (referenced.FullName?.StartsWith("Avalonia.Controls", StringComparison.Ordinal) == true)
            offenders.Add($"{owner.FullName} -> {referenced.FullName}");

        if (referenced.IsArray)
            CheckType(referenced.GetElementType(), owner, offenders);
        else if (referenced.IsGenericType)
        {
            foreach (var argument in referenced.GetGenericArguments())
                CheckType(argument, owner, offenders);
        }
    }
}
