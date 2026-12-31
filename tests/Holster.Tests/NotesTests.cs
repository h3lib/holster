namespace Holster.Tests;

public class NotesTests
{
    [Fact]
    public void Only_what_changed_is_read() => Assert.Equal(
        [new("New", IsHeading: true), new("Quit game closes it.", Level: 0), new("It asks.", Level: 1), new("Good to know", IsHeading: true), new("Quit first.", Level: 0)],
        Notes.Read("**New**\n\n- **Quit game** closes it.\n  - It asks.\n\n**Install**\n\n- Run `a.exe`.\n\n**Good to know**\n\n- Quit first.\n\n**Not tried yet**\n\n- a headset\n\nSHA-256:\n\n- zip: `00`\n"));

    [Fact]
    public void Without_headings_the_first_paragraph_counts() =>
        Assert.Equal([new("Mods can be up to 1 GB.")], Notes.Read("[Mods](https://a.b/c#d) can be up to 1 GB.\r\n\r\nRun `a.exe`.\r\n\r\n- a headset\r\n"));

    [Fact]
    public void Nothing_gives_nothing() => Assert.Empty(Notes.Read(""));
}
