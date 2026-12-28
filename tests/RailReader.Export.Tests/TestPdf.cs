namespace RailReader.Export.Tests;

/// <summary>Tests that write a PDF with SkiaSharp hold <see cref="Exclusive"/> while they do. On Windows,
/// writing PDFs from several threads at once can give one an all-zero ToUnicode map: it looks right but its
/// text extracts as nothing, so an unrelated assertion fails now and then (railreader2#343). The default
/// typeface is one shared instance, and xunit runs test classes in parallel.</summary>
internal static class TestPdf
{
    private static readonly Lock s_gate = new();

    /// <summary>Use as the first <c>using</c> of the method or block, so it is released after the document
    /// is closed (the font tables are written then).</summary>
    public static IDisposable Exclusive()
    {
        s_gate.Enter();
        return new Releaser();
    }

    private sealed class Releaser : IDisposable
    {
        public void Dispose() => s_gate.Exit();
    }
}
