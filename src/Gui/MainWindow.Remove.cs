namespace ERConventionChecker.Gui;

/// <summary>
/// Remove highlighted files (5c part 6), on both tabs: the files of the highlighted rows are taken off that tab's list,
/// a DDS with its source; a source's rows alone take only the source off its DDS, as Remove source does. Nothing on
/// disk changes; the files left keep their ticks and whether they are open or closed.
/// </summary>
internal partial class MainWindow
{
    /// <summary>Sets up both lists' Remove highlighted files (from the constructor).</summary>
    void SetUpRemove()
    {
        FlverList.RemoveRequested += RemoveFlver;
        MapList.RemoveRequested += RemoveMaps;
    }

    void RemoveFlver(ListRemoval removal)
    {
        if (busy || removal.Files.Count == 0)
            return;
        checkedFiles.RemoveAll(f => removal.Files.Contains(f.Path, StringComparer.OrdinalIgnoreCase));
        FlverList.ShowKeeping(checkedFiles.Select(f => new ListedFile(f.Path, f.Outcome)));
        AfterRemove();
    }

    void RemoveMaps(ListRemoval removal)
    {
        if (busy || removal.Files.Count + removal.Sources.Count == 0)
            return;
        checkedMaps.RemoveAll(m => removal.Files.Contains(m.Path, StringComparer.OrdinalIgnoreCase));
        foreach (var dds in removal.Files.Concat(removal.Sources))
            sources.Remove(dds);
        MapList.ShowKeeping(MapRows());
        AfterRemove();
    }

    /// <summary>The status line, the buttons and the preview follow the lists.</summary>
    void AfterRemove()
    {
        SetStatus(Summary);
        ShowCheckAgain();
    }
}
