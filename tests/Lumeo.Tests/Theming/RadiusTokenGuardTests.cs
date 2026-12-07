using Xunit;

namespace Lumeo.Tests.Theming;

/// <summary>
/// Source-level guard for the 4.1.0 radius-token wave (consumer report: the Switch —
/// and, on audit, ~70 more spots across ~40 components — ignored the theme radius
/// because of hardcoded <c>rounded-full</c>; in a sharp theme everything squared off
/// except those elements). Thematic rounding now maps to
/// <c>rounded-[calc(var(--radius)*N)]</c>, which is pixel-identical at stock radii and
/// squares off with the theme.
///
/// This test pins the wave: <c>rounded-full</c> may only appear in the audited
/// allowlist below — components whose roundness is SEMANTIC and must survive any theme
/// (radio indicators, spinners, drag affordances, circular avatar contracts and their
/// embedded-avatar followers). Adding <c>rounded-full</c> anywhere else fails this test:
/// either use the token mapping, or — if the new circle is genuinely semantic — add the
/// file to the allowlist WITH a category comment.
/// </summary>
public class RadiusTokenGuardTests
{
    // Audited 2026-07 (radius-token wave). Keep categorized; keep sorted within category.
    private static readonly HashSet<string> AllowedFiles = new(StringComparer.OrdinalIgnoreCase)
    {
        // Selection semantics — a square radio reads as a checkbox.
        "src/Lumeo/UI/RadioGroup/RadioGroupItem.razor",
        "src/Lumeo.DataGrid/UI/DataGrid/DataGridRow.razor",

        // Loading indicators — the circle IS the indicator.
        "src/Lumeo/UI/Spinner/Spinner.razor",
        // shadcn keeps the progress track and bar rounded-full at every theme radius
        // (measured live 2026-09-01); a bar is a bar, not a card corner. 5.1 alignment.
        "src/Lumeo/UI/Progress/Progress.razor",
        // shadcn's slider track, range and thumb are rounded-full at every theme radius too
        "src/Lumeo/UI/Slider/Slider.razor",

        // Pick-point / drag affordances — platform-recognized circles.
        "src/Lumeo/UI/ColorPicker/ColorPicker.razor",
        "src/Lumeo/UI/Drawer/DrawerContent.razor",
        "src/Lumeo.Gantt/UI/GanttChart/GanttBar.razor",
        // The slide-to-confirm track is a pill with a circular thumb, like a switch or slider:
        // the thumb must stay a circle inside the track at every theme radius.
        "src/Lumeo.Motion/UI/SlideToConfirm/SlideToConfirm.razor",

        // Circular-avatar contract (Shape=Circle stays literal; Themed opts into the
        // token) and its embedded-avatar followers.
        "src/Lumeo/UI/Avatar/Avatar.razor",
        "src/Lumeo/UI/Avatar/AvatarGroup.razor",
        "src/Lumeo/UI/Chip/Chip.razor",
        "src/Lumeo/UI/FileUpload/FileUpload.razor",
        "src/Lumeo/UI/Kanban/KanbanCard.razor",
        "src/Lumeo/UI/Mention/Mention.razor",
        "src/Lumeo/UI/Skeleton/SkeletonCircle.razor",

        // Explicit pill opt-in — Badge's Pill parameter is the caller asking for a pill
        // whatever the theme says, the same contract as Avatar's Shape=Circle above. The
        // DEFAULT badge shape is rounded-sm and does follow the theme; only this opt-in is
        // literal. Mirrors reui's own `radius=full` variant (audited 2026-08, 5.0 alignment).
        "src/Lumeo/UI/Badge/Badge.razor",

        // Mirrors the circular map-marker glyph — must match the marker, not the theme.
        "src/Lumeo.Maps/UI/Map/MapLegendItem.razor",

        // LiquidGauge Shape=Circle: the gauge vessel IS a circle (Shape=Rounded uses the token scale).
        "src/Lumeo.Motion/UI/LiquidGauge/LiquidGauge.razor",
    };

    private static string RepoRoot()
    {
        // Walk up from the test assembly to the repo root (the dir containing Lumeo.slnx).
        var dir = AppContext.BaseDirectory;
        while (dir is not null && !File.Exists(Path.Combine(dir, "Lumeo.slnx")))
            dir = Path.GetDirectoryName(dir);
        Assert.NotNull(dir);
        return dir!;
    }

    [Fact]
    public void RoundedFull_Only_Appears_In_The_Audited_Semantic_Allowlist()
    {
        var root = RepoRoot();
        var offenders = new List<string>();

        foreach (var uiDir in Directory.EnumerateDirectories(Path.Combine(root, "src"))
                     .Select(p => Path.Combine(p, "UI"))
                     .Where(Directory.Exists))
        {
            foreach (var file in Directory.EnumerateFiles(uiDir, "*.razor", SearchOption.AllDirectories))
            {
                if (!File.ReadAllText(file).Contains("rounded-full")) continue;
                var rel = Path.GetRelativePath(root, file).Replace('\\', '/');
                if (!AllowedFiles.Contains(rel))
                    offenders.Add(rel);
            }
        }

        Assert.True(offenders.Count == 0,
            "rounded-full outside the audited semantic allowlist (use rounded-[calc(var(--radius)*N)] " +
            "for thematic rounding, or extend the allowlist with a category comment): " +
            string.Join(", ", offenders));
    }

    [Fact]
    public void Every_Allowlisted_File_Still_Exists_And_Still_Uses_RoundedFull()
    {
        // Keeps the allowlist honest — entries whose file was deleted/renamed or no
        // longer contains rounded-full must be pruned, or the list rots into noise.
        var root = RepoRoot();
        var stale = AllowedFiles
            .Where(rel =>
            {
                var abs = Path.Combine(root, rel.Replace('/', Path.DirectorySeparatorChar));
                return !File.Exists(abs) || !File.ReadAllText(abs).Contains("rounded-full");
            })
            .ToList();

        Assert.True(stale.Count == 0, "stale allowlist entries (prune them): " + string.Join(", ", stale));
    }
}
