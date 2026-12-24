using System;
using System.IO;
using System.Runtime.CompilerServices;

namespace KanbanCards.Tests;

internal static class TestEnvironment
{
    /// <summary>Tests must never read or write the cards, settings or log of the person running them.</summary>
    [ModuleInitializer]
    internal static void UseTemporaryDataDirectory()
    {
        var path = Path.Combine(Path.GetTempPath(), "KanbanCardsTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(path);
        Environment.SetEnvironmentVariable("KANBANCARDS_DATA_DIR", path);
    }
}
