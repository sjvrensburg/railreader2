using RailReader2;
using Xunit;

namespace RailReader.Export.Tests.Updates;

public class StartupArgsTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("rr args ").FullName;
    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private string MakePdf(string name)
    {
        var path = Path.Combine(_dir, name);
        File.WriteAllText(path, "");
        return path;
    }

    [Fact]
    public void QuotedPath_IsUsedAsIs()
    {
        var pdf = MakePdf("Draft - annotated.pdf");
        Assert.Equal(pdf, App.FindStartupDocument([pdf]));
    }

    [Fact]
    public void UnquotedPathWithSpaces_IsJoined()
    {
        var pdf = MakePdf("226204707 Research Write Up Draft - annotated.pdf");
        Assert.Equal(pdf, App.FindStartupDocument(pdf.Split(' ')));
    }

    [Fact]
    public void UnquotedPath_AfterFlagWithValue_IsJoined()
    {
        var pdf = MakePdf("a b.pdf");
        Assert.Equal(pdf, App.FindStartupDocument(["--page", "3", .. pdf.Split(' '), "--rail"]));
    }

    [Fact]
    public void NothingExists_ReturnsNull()
        => Assert.Null(App.FindStartupDocument([Path.Combine(_dir, "missing"), "file.pdf"]));

    [Fact]
    public void OpenFlags_GiveEveryExistingDocumentInOrder()
    {
        var a = MakePdf("first doc.pdf");
        var b = MakePdf("second.pdf");
        var missing = Path.Combine(_dir, "gone.pdf");
        Assert.Equal([a, b], App.FindStartupDocuments(["--open", a, "--open", missing, "--open", b]));
    }

    [Fact]
    public void OpenFlags_WinOverPositionalArguments()
    {
        var a = MakePdf("a.pdf");
        var b = MakePdf("b.pdf");
        // With --open present only those documents open; a bare path beside them is ignored.
        Assert.Equal([b], App.FindStartupDocuments([a, "--open", b]));
    }

    [Fact]
    public void RestartCommand_PassesEachDocumentAsOpenFlag()
    {
        var a = MakePdf("one two.pdf");
        var b = MakePdf("three.pdf");
        var psi = RailReader2.Services.AppRestart.Command([a, b]);
        Assert.NotNull(psi);
        var args = psi!.ArgumentList.ToList();
        Assert.Equal(["--open", a, "--open", b], args.Skip(args.Count - 4));
        // What the restart passes, the new instance reads back.
        Assert.Equal([a, b], App.FindStartupDocuments(args.Skip(args.Count - 4).ToArray()));
    }
}
