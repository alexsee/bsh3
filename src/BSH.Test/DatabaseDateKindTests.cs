// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Data;
using Brightbits.BSH.Engine.Database;
using NUnit.Framework;

namespace BSH.Test;

public class DatabaseDateKindTests
{
    private static readonly DateTime Expected = new(2026, 1, 2, 3, 4, 5);

    [Test]
    public void BackupDateIsLocal()
    {
        using var reader = CreateReader("02-01-2026 03-04-05");

        AssertLocal(reader.GetDateTimeParsed("date", "dd-MM-yyyy HH-mm-ss"));
    }

    [Test]
    [SetCulture("en-US")]
    public void ScheduleDateIsLocal()
    {
        using var reader = CreateReader("02.01.2026 03:04:05");

        AssertLocal(reader.GetDateTimeParsed("date"));
    }

    [Test]
    public void FileDateIsLocal()
    {
        using var reader = CreateReader(Expected);

        AssertLocal(DbUtils.GetDateTime(reader, "date"));
    }

    private static void AssertLocal(DateTime actual)
    {
        Assert.That(actual, Is.EqualTo(Expected));

        Assert.That(actual.Kind, Is.EqualTo(DateTimeKind.Local));
        Assert.That(actual.ToLocalTime(), Is.EqualTo(Expected));
    }

    private static DataTableReader CreateReader<T>(T value)
    {
        var table = new DataTable();
        table.Columns.Add("date", typeof(T));
        table.Rows.Add(value);

        var reader = table.CreateDataReader();
        reader.Read();
        return reader;
    }
}
