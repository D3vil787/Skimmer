using Xunit;

namespace Skimmer.Tests;

public class UpdateHistoryTests
{
    const string History = "Русский\n\nv0.9.0\n\n- Обновление\n\nv0.8.1 — История\n\nv0.1.0 — Старт\n\nEnglish\n\nv0.9.0\n\n- Update\n\nv0.8.1 — History\n\nv0.1.0 — Start";

    [Fact]
    public void ShowsRussianHistoryIncludingOlderVersions()
    {
        var text = UpdateForm.FormatHistory(History.ReplaceLineEndings(), "ru", "0.8.1", "установлена");
        Assert.StartsWith("v0.9.0", text);
        Assert.Contains("v0.8.1 (установлена) — История", text);
        Assert.EndsWith("v0.1.0 — Старт", text);
    }

    [Fact]
    public void MarksEnglishHeadingWithoutMatchingVersionPrefixes()
    {
        var text = UpdateForm.FormatHistory(History + "\nv0.9.01 — Other", "en", "0.9.0", "installed");
        Assert.StartsWith("v0.9.0 (installed)", text);
        Assert.Contains("v0.8.1 — History", text);
        Assert.EndsWith("v0.9.01 — Other", text);
        Assert.DoesNotContain("Старт", text);
    }

    [Fact]
    public void PreservesLongHistoryAndUnstructuredNotes()
    {
        var longNote = new string('a', 5000) + " — end";
        Assert.Equal(longNote, UpdateForm.FormatHistory(longNote, "ru", "1.0.0", "installed"));
        Assert.EndsWith(longNote, UpdateForm.FormatHistory(History + longNote, "en", "0.8.1", "installed"));
    }
}
