// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using Brightbits.BSH.Engine.Exceptions;
using NUnit.Framework;

namespace BSH.Test;

/// <summary>
/// Both apps show the messages of engine exceptions, so every constructor must set a text from the engine's
/// Resources. Users saw "Exception of type '...' was thrown" (#838) and German texts on an English Windows.
/// </summary>
public class EngineExceptionMessageTests
{
    private static IEnumerable<TestCaseData> Constructors() =>
        typeof(DeviceNotReadyException).Assembly.GetExportedTypes()
            .Where(type => type.IsSubclassOf(typeof(Exception)))
            .SelectMany(type => type.GetConstructors())
            .Select(constructor => new TestCaseData(constructor).SetArgDisplayNames(
                [constructor.DeclaringType.Name, .. constructor.GetParameters().Select(parameter => parameter.Name)]));

    [TestCaseSource(nameof(Constructors))]
    public void MessageIsTranslated(ConstructorInfo constructor)
    {
        var german = GetMessage(constructor, "de");
        var english = GetMessage(constructor, "en");

        Assert.That(german, Does.Not.Contain(constructor.DeclaringType.FullName),
            "Pass a text from BSH.Engine/Properties/Resources to the base constructor.");
        Assert.That(english, Is.Not.EqualTo(german),
            "Take the message from BSH.Engine/Properties/Resources instead of a string literal.");
    }

    private static string GetMessage(ConstructorInfo constructor, string culture)
    {
        var previous = CultureInfo.CurrentUICulture;
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(culture);
        try
        {
            var arguments = constructor.GetParameters().Select(parameter => CreateArgument(parameter.ParameterType)).ToArray();
            return ((Exception)constructor.Invoke(arguments)).Message;
        }
        finally
        {
            CultureInfo.CurrentUICulture = previous;
        }
    }

    private static object CreateArgument(Type type)
    {
        if (type == typeof(Exception))
        {
            return new IOException("cause");
        }

        if (type == typeof(string))
        {
            return "text";
        }

        return type == typeof(IReadOnlyList<string>) ? new[] { "first", "second" } : Activator.CreateInstance(type);
    }
}
