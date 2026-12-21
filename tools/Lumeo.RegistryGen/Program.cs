using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Lumeo.RegistryGen;

// Lumeo Registry Generator
// Scans src/Lumeo/UI/*/ and produces src/Lumeo/registry/registry.json
// Usage: dotnet run --project tools/Lumeo.RegistryGen [--lumeo-root <path>]

var repoRoot = FindRepoRoot(Environment.CurrentDirectory)
               ?? throw new InvalidOperationException("Could not locate Lumeo repo root (no Lumeo.slnx found).");

// Single source of truth: the lockstep <Version> in Directory.Build.props.
// Hardcoding it here is how registry.json/components-api.json drifted to a
// stale rc.NN label across releases — read it instead so they can't.
var lumeoVersion = ReadLockstepVersion(repoRoot);

// Scan core + every satellite package's UI directory. Discovery is automatic:
// any directory matching src/Lumeo*/UI is included, so adding a new satellite
// (e.g. Lumeo.FileViewer) doesn't need a hand-edit here. Before auto-discovery
// the list was hardcoded — when src/Lumeo.PdfViewer was added without
// updating this array, its component silently disappeared from the registry
// and `lumeo add pdf-viewer` returned 404 for two patch versions.
//
// Excludes: SourceGenerators (no UI), test/template/tooling projects.
var srcDir = Path.Combine(repoRoot, "src");
var uiRoots = Directory
    .EnumerateDirectories(srcDir, "Lumeo*", SearchOption.TopDirectoryOnly)
    .Where(d =>
    {
        var name = Path.GetFileName(d);
        if (string.Equals(name, "Lumeo.SourceGenerators", StringComparison.OrdinalIgnoreCase)) return false;
        return Directory.Exists(Path.Combine(d, "UI"));
    })
    .Select(d => Path.Combine(d, "UI"))
    // Stable ordering: core first, then satellites alphabetically. Keeps
    // registry diffs reviewable across runs.
    .OrderBy(p => Path.GetFileName(Path.GetDirectoryName(p)!) == "Lumeo" ? 0 : 1)
    .ThenBy(p => p, StringComparer.OrdinalIgnoreCase)
    .ToArray();

if (uiRoots.Length == 0)
{
    Console.Error.WriteLine($"No UI roots discovered under {srcDir}.");
    return 1;
}
Console.WriteLine($"Discovered {uiRoots.Length} UI root(s): {string.Join(", ", uiRoots.Select(r => Path.GetRelativePath(repoRoot, r)))}");

var outputDir = Path.Combine(repoRoot, "src", "Lumeo", "registry");
var outputPath = Path.Combine(outputDir, "registry.json");

Directory.CreateDirectory(outputDir);

var coreUiRoot = uiRoots[0];
if (!Directory.Exists(coreUiRoot))
{
    Console.Error.WriteLine($"Core UI root not found: {coreUiRoot}");
    return 1;
}

// NuGet package map — components that live in satellite packages.
// Everything not listed here defaults to the "Lumeo" core package.
var componentToPackage = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
{
    // Charts satellite
    ["Chart"] = "Lumeo.Charts",
    // DataGrid satellite
    ["DataGrid"] = "Lumeo.DataGrid",
    ["DataTable"] = "Lumeo.DataGrid",
    ["Filter"] = "Lumeo.DataGrid",
    ["Filters"] = "Lumeo.DataGrid",
    // CodeEditor satellite
    ["CodeEditor"] = "Lumeo.CodeEditor",
    // Editor satellite
    ["RichTextEditor"] = "Lumeo.Editor",
    // Scheduler satellite
    ["Scheduler"] = "Lumeo.Scheduler",
    // Spreadsheet satellite
    ["Spreadsheet"] = "Lumeo.Spreadsheet",
    // Gantt satellite
    ["Gantt"] = "Lumeo.Gantt",
    ["GanttChart"] = "Lumeo.Gantt",
    // Flow satellite
    ["FlowCanvas"] = "Lumeo.Flow",
    // PdfViewer satellite
    ["PdfViewer"] = "Lumeo.PdfViewer",
    // Maps satellite
    ["Map"] = "Lumeo.Maps",
    ["MapMarker"] = "Lumeo.Maps",
    ["MapHeatmap"] = "Lumeo.Maps",
    ["MapLegend"] = "Lumeo.Maps",
    ["MapLegendItem"] = "Lumeo.Maps",
    ["MapPopup"] = "Lumeo.Maps",
    ["MapArc"] = "Lumeo.Maps",
    ["MapCircle"] = "Lumeo.Maps",
    ["MapPolygon"] = "Lumeo.Maps",
    ["MapPolyline"] = "Lumeo.Maps",
    // Motion satellite — Phase 1 (7 components)
    ["BlurFade"] = "Lumeo.Motion",
    ["BorderBeam"] = "Lumeo.Motion",
    ["Marquee"] = "Lumeo.Motion",
    ["MorphPopover"] = "Lumeo.Motion",
    ["NumberTicker"] = "Lumeo.Motion",
    ["PageFlip"] = "Lumeo.Motion",
    ["ShimmerButton"] = "Lumeo.Motion",
    ["Sparkles"] = "Lumeo.Motion",
    ["SpoilerText"] = "Lumeo.Motion",
    ["LiquidGauge"] = "Lumeo.Motion",
    ["TextReveal"] = "Lumeo.Motion",
    // Motion satellite — Phase 2
    ["AnimatedBeam"] = "Lumeo.Motion",
    ["Confetti"] = "Lumeo.Motion",
    ["Dock"] = "Lumeo.Motion",
    ["HoldButton"] = "Lumeo.Motion",
    ["SlideToConfirm"] = "Lumeo.Motion",
    ["MarkingMenu"] = "Lumeo.Motion",
    ["PhotoStraighten"] = "Lumeo.Motion",
    ["Envelope"] = "Lumeo.Motion",
    ["SpinViewer"] = "Lumeo.Motion",
    ["OrbitingIcons"] = "Lumeo.Motion",
    ["FocusLens"] = "Lumeo.Motion",
    ["FolderFloat"] = "Lumeo.Motion",
    ["Shredder"] = "Lumeo.Motion",
    ["TextPath"] = "Lumeo.Motion",
    ["SplitFlapText"] = "Lumeo.Motion",
    ["Keycaps"] = "Lumeo.Motion",
    ["CodeMorph"] = "Lumeo.Motion",
    ["ArcList"] = "Lumeo.Motion",
    ["FanHover"] = "Lumeo.Motion",
    ["ClickStack"] = "Lumeo.Motion",
    ["StoryPlayer"] = "Lumeo.Motion",
    ["MorphingDock"] = "Lumeo.Motion",
    ["CenterFlow"] = "Lumeo.Motion",
    ["NetworkGraph"] = "Lumeo.Motion",
    ["Pipeline"] = "Lumeo.Motion",
    ["TearTicket"] = "Lumeo.Motion",
    ["ReceiptPrinter"] = "Lumeo.Motion",
    ["MoodSlider"] = "Lumeo.Motion",
    ["PatternLock"] = "Lumeo.Motion",
    ["RubberStamp"] = "Lumeo.Motion",
};

// Category map derived from README.md structure.
// Keep in sync with README.md when adding components.
var categoryMap = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
{
    // Layout
    ["Stack"] = "Layout",
    ["Flex"] = "Layout",
    ["Grid"] = "Layout",
    ["Container"] = "Layout",
    ["AppShell"] = "Layout",
    ["Center"] = "Layout",
    ["Spacer"] = "Layout",
    ["AspectRatio"] = "Layout",
    ["Resizable"] = "Layout",
    ["ScrollArea"] = "Layout",
    ["Separator"] = "Layout",
    // Typography
    ["Text"] = "Typography",
    ["Heading"] = "Typography",
    ["Link"] = "Typography",
    ["Code"] = "Typography",
    ["Terminal"] = "Typography",
    // Forms
    ["Input"] = "Forms",
    ["Select"] = "Forms",
    ["Combobox"] = "Forms",
    ["DatePicker"] = "Forms",
    ["DateTimePicker"] = "Forms",
    ["TimePicker"] = "Forms",
    ["NumberInput"] = "Forms",
    ["PasswordInput"] = "Forms",
    ["InputMask"] = "Forms",
    ["Checkbox"] = "Forms",
    ["Switch"] = "Forms",
    ["RadioGroup"] = "Forms",
    ["Slider"] = "Forms",
    ["Toggle"] = "Forms",
    ["ToggleGroup"] = "Forms",
    ["FileUpload"] = "Forms",
    ["OtpInput"] = "Forms",
    ["TagInput"] = "Forms",
    ["ColorPicker"] = "Forms",
    ["IconPicker"] = "Forms",
    ["Textarea"] = "Forms",
    ["Form"] = "Forms",
    ["Mention"] = "Forms",
    ["MentionText"] = "Forms",
    ["Cascader"] = "Forms",
    ["Segmented"] = "Forms",
    ["Rating"] = "Forms",
    ["InplaceEditor"] = "Forms",
    ["RichTextEditor"] = "Forms",
    ["CodeEditor"] = "Forms",
    // Data Display
    ["Table"] = "Data Display",
    ["DataTable"] = "Data Display",
    ["DataGrid"] = "Data Display",
    ["PivotGrid"] = "Data Display",
    ["Card"] = "Data Display",
    ["Badge"] = "Data Display",
    ["Ribbon"] = "Data Display",
    ["Chip"] = "Data Display",
    ["Avatar"] = "Data Display",
    ["Calendar"] = "Data Display",
    ["Descriptions"] = "Data Display",
    ["DiffViewer"] = "Data Display",
    ["RewriteDiff"] = "Data Display",
    ["LogViewer"] = "Data Display",
    ["Statistic"] = "Data Display",
    ["Countdown"] = "Data Display",
    ["RelativeTime"] = "Data Display",
    ["StatusDot"] = "Data Display",
    ["Timeline"] = "Data Display",
    ["Steps"] = "Data Display",
    ["Image"] = "Data Display",
    ["VideoEmbed"] = "Data Display",
    ["Identicon"] = "Data Display",
    ["ImageCompare"] = "Data Display",
    ["TreeView"] = "Data Display",
    ["OrgChart"] = "Data Display",
    ["TreeSelect"] = "Forms",
    ["QRCode"] = "Data Display",
    ["Watermark"] = "Data Display",
    ["List"] = "Data Display",
    ["Scheduler"] = "Data Display",
    ["Spreadsheet"] = "Data Display",
    ["Sparkline"] = "Data Display",
    ["Gantt"] = "Data Display",
    ["GanttChart"] = "Data Display",
    ["FlowCanvas"] = "Data Display",
    ["Map"] = "Data Display",
    ["MapMarker"] = "Data Display",
    ["MapHeatmap"] = "Data Display",
    ["MapLegend"] = "Data Display",
    ["MapLegendItem"] = "Data Display",
    ["MapPopup"] = "Data Display",
    ["MapArc"] = "Data Display",
    ["MapCircle"] = "Data Display",
    ["MapPolygon"] = "Data Display",
    ["MapPolyline"] = "Data Display",
    // Feedback
    ["Toast"] = "Feedback",
    ["Alert"] = "Feedback",
    ["Progress"] = "Feedback",
    ["Spinner"] = "Feedback",
    ["Skeleton"] = "Feedback",
    ["EmptyState"] = "Feedback",
    ["Result"] = "Feedback",
    // Overlay
    ["Dialog"] = "Overlay",
    ["Sheet"] = "Overlay",
    ["Drawer"] = "Overlay",
    ["AlertDialog"] = "Overlay",
    ["Popover"] = "Overlay",
    ["Tooltip"] = "Overlay",
    ["HoverCard"] = "Overlay",
    ["ContextMenu"] = "Overlay",
    ["DropdownMenu"] = "Overlay",
    ["Command"] = "Overlay",
    ["PopConfirm"] = "Overlay",
    ["Tour"] = "Overlay",
    ["Overlay"] = "Overlay",
    // New components
    ["Stepper"] = "Navigation",
    ["Window"] = "Overlay",
    ["Toolbar"] = "Navigation",
    ["AppBar"] = "Navigation",
    ["Gauge"] = "Data Display",
    ["UptimeCard"] = "Data Display",
    ["TrimRange"] = "Forms",
    ["ChapterRail"] = "Forms",
    ["SelectionBar"] = "Navigation",
    ["SlashMenu"] = "Navigation",
    ["CreditCard"] = "Forms",
    ["KeyReveal"] = "Forms",
    ["CronSchedule"] = "Data Display",
    ["Testimonial"] = "Data Display",
    ["EmojiPicker"] = "Forms",
    ["Reactions"] = "Forms",
    ["Barcode"] = "Data Display",
    ["RingProgress"] = "Feedback",
    ["Highlighter"] = "Typography",
    ["FileManager"] = "Data Display",
    ["PdfViewer"] = "Data Display",
    ["FileViewer"] = "Data Display",
    ["QueryBuilder"] = "Forms",
    // Navigation
    ["Tabs"] = "Navigation",
    ["Breadcrumb"] = "Navigation",
    ["Pagination"] = "Navigation",
    ["Sidebar"] = "Navigation",
    ["BottomNav"] = "Navigation",
    ["Menubar"] = "Navigation",
    ["NavigationMenu"] = "Navigation",
    ["MegaMenu"] = "Navigation",
    ["BranchedMenu"] = "Navigation",
    ["Accordion"] = "Navigation",
    ["Collapsible"] = "Navigation",
    ["Scrollspy"] = "Navigation",
    ["BackToTop"] = "Navigation",
    ["Affix"] = "Navigation",
    ["SpeedDial"] = "Navigation",
    ["Splitter"] = "Navigation",
    ["Carousel"] = "Navigation",
    // AI
    ["PromptInput"] = "AI",
    ["StreamingText"] = "AI",
    ["AgentMessageList"] = "AI",
    ["ToolCallCard"] = "AI",
    ["ReasoningDisplay"] = "AI",
    // Motion
    ["Marquee"] = "Motion",
    ["MorphPopover"] = "Motion",
    ["NumberTicker"] = "Motion",
    ["PageFlip"] = "Motion",
    ["TextReveal"] = "Motion",
    ["BlurFade"] = "Motion",
    ["BorderBeam"] = "Motion",
    ["ShimmerButton"] = "Motion",
    ["Sparkles"] = "Motion",
    ["SpoilerText"] = "Motion",
    ["LiquidGauge"] = "Motion",
    ["AnimatedBeam"] = "Motion",
    ["Confetti"] = "Motion",
    ["Dock"] = "Motion",
    ["HoldButton"] = "Motion",
    ["SlideToConfirm"] = "Motion",
    ["MarkingMenu"] = "Motion",
    ["PhotoStraighten"] = "Motion",
    ["Envelope"] = "Motion",
    ["SpinViewer"] = "Motion",
    ["OrbitingIcons"] = "Motion",
    ["FocusLens"] = "Motion",
    ["FolderFloat"] = "Motion",
    ["Shredder"] = "Motion",
    ["TextPath"] = "Motion",
    ["SplitFlapText"] = "Motion",
    ["Keycaps"] = "Motion",
    ["CodeMorph"] = "Motion",
    ["ArcList"] = "Motion",
    ["FanHover"] = "Motion",
    ["ClickStack"] = "Motion",
    ["StoryPlayer"] = "Motion",
    ["MorphingDock"] = "Motion",
    ["CenterFlow"] = "Motion",
    ["NetworkGraph"] = "Motion",
    ["Pipeline"] = "Motion",
    ["TearTicket"] = "Motion",
    ["ReceiptPrinter"] = "Motion",
    ["MoodSlider"] = "Motion",
    ["PatternLock"] = "Motion",
    ["RubberStamp"] = "Motion",
    // Dashboard
    ["Bento"] = "Dashboard",
    ["KpiCard"] = "Dashboard",
    ["SparkCard"] = "Dashboard",
    ["Delta"] = "Dashboard",
    ["PickList"] = "Dashboard",
    // Drag & Drop
    ["Kanban"] = "Drag & Drop",
    ["Sortable"] = "Drag & Drop",
    ["Transfer"] = "Drag & Drop",
    ["Filter"] = "Data Display",
    ["Filters"] = "Data Display",
    // Charts (subgroup of Data Display per docs nav v2)
    ["Chart"] = "Data Display",
    // Utility
    ["Button"] = "Forms",
    ["Icon"] = "Utility",
    ["Kbd"] = "Utility",
    ["Label"] = "Utility",
    ["ThemeSwitcher"] = "Utility",
    ["ThemeToggle"] = "Utility",
    ["DensityScope"] = "Utility",
    // Forms / actions (3.3–3.5 additions)
    ["ConfirmButton"] = "Forms",
    ["UploadTrigger"] = "Forms",
    ["OverlayForm"] = "Forms",
    // Marketing / landing-page primitives (3.4 Splash Kit)
    ["Hero"] = "Marketing",
    ["FeatureGrid"] = "Marketing",
    ["FeatureItem"] = "Marketing",
    ["CTASection"] = "Marketing",
};

// One-line descriptions (hand-written-ish, name-based).
var descriptions = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
{
    ["Stepper"] = "Stateful multi-step wizard with navigation, validation gating, and header indicators.",
    ["Window"] = "Non-modal draggable and resizable floating panel with minimize and maximize support.",
    ["Gauge"] = "Single-value gauge with radial, arc, and linear variants and threshold colour bands.",
    ["SelectionBar"] = "Bar that shows how many items are selected, hosts the bulk actions and a deselect button; hidden at zero, sticky or fixed, optional More menu for overflowing actions.",
    ["SlashMenu"] = "The \"/\" menu of note and document editors: a focus-less listbox the host drives with a query and forwarded keys, with groups, shortcuts, emoji glyphs and an empty state.",
    ["UptimeCard"] = "Status-page card: per-service day bars coloured by status, uptime percentage, date axis and a click-through incident log; Gregorian or Jalali.",
    ["TrimRange"] = "Trim a waveform or clip: two grips and a draggable selection, ruler, start/length/end times and an optional preview that plays only the selection.",
    ["ChapterRail"] = "Chapter timeline and scrubber: a segment per chapter, played fill, playhead, hover/focus/drag preview card with thumbnail, snapping to chapter starts.",
    ["CreditCard"] = "Payment card form: number, expiry, CVV and cardholder name with live formatting, card-type detection and a card picture that follows the fields. UI only; real payments need a PCI-compliant provider.",
    ["EmojiPicker"] = "Emoji picker: search over English names and keywords, category tabs, a frequently used list, an optional skin tone and keyboard navigation through the grid.",
    ["Reactions"] = "Emoji reactions on a message: a hover/focus bar of quick reactions, count chips that toggle, and a smile that opens the full emoji panel. The app owns the counts.",
    ["Gantt"] = "DEPRECATED, removed in 6.0 — use GanttChart. The legacy SVG timeline (gantt-v2).",
    ["GanttChart"] = "Project timeline with dependency arrows, milestones, hierarchy tree pane, summary rollups, and a reject/accept/adjust drag commit gate.",
    ["FlowCanvas"] = "Node/flow editor canvas — templated nodes, SVG edges, pan, pointer-anchored wheel zoom, node drag with snapping, background grid and zoom controls.",
    ["Barcode"] = "Inline SVG Code 128B barcode renderer (scannable).",
    ["RingProgress"] = "Circular determinate progress ring with optional centre label or custom content.",
    ["Highlighter"] = "Wraps occurrences of one or more search terms in the text with highlight marks.",
    ["FileManager"] = "Headless file and folder explorer — folder tree, breadcrumb path, list/grid views, lazy loading, inline rename, context-menu operations.",
    ["PdfViewer"] = "Inline PDF document viewer powered by pdf.js — page navigation, zoom controls, optional text search, and download.",
    ["FileViewer"] = "Universal file preview — auto-detects type from MIME / extension and renders PDF, images, video, audio, Markdown, JSON, CSV, source code (CodeMirror), and plain text inline; unknown types fall back to a download CTA. Pluggable per-kind renderer overrides; auth-aware HttpClient hook.",
    ["QueryBuilder"] = "Visual AND/OR predicate-tree builder; serializes to JSON or a LINQ predicate.",
    ["Toolbar"] = "Horizontal toolbar container with separator, spacer, and group sub-components.",
    ["AppBar"] = "Top application bar with start, center, and end slots; sticky and elevated variants.",
    ["AppShell"] = "The frame around every page of an app: header, sidebar, main area, optional aside and footer on one grid, with page or main scrolling, four variants, a skip link and a no-JavaScript aside drawer. The sidebar slot is the existing Sidebar.",
    ["Accordion"] = "Vertically stacked collapsible sections that expand to reveal content.",
    ["Affix"] = "Pins an element to the viewport edge as the user scrolls.",
    ["AgentMessageList"] = "Chat message stream for AI agents with role-based styling.",
    ["Alert"] = "Inline callout for status, warning, or informational messages.",
    ["AlertDialog"] = "Modal confirmation dialog that interrupts the user for destructive actions.",
    ["AspectRatio"] = "Constrains child content to a fixed width-to-height ratio.",
    ["Avatar"] = "Circular user image with initials fallback and status indicator.",
    ["BackToTop"] = "Floating button that scrolls the page back to the top.",
    ["Badge"] = "Small label for counts, statuses, or category tags.",
    ["Ribbon"] = "Wraps content and lays a diagonal corner band with a short uppercase label (new, sale, beta); four corners, theme variants, clipped to the wrapper radius.",
    ["CronSchedule"] = "Visual display of a standard 5-field cron expression: per-field breakdown, a localised plain-language summary and an optional list of upcoming runs. Ships the CronExpression parser.",
    ["Testimonial"] = "Customer testimonials as a standalone card, a responsive grid or a pure-CSS looping marquee with semantic figure/blockquote markup.",
    ["KeyReveal"] = "Masked secret with a character-by-character reveal (hold or toggle), a countdown and a copy action that never reads the value from the DOM.",
    ["Bento"] = "Masonry grid for dashboard tiles and marketing feature layouts.",
    ["AnimatedBeam"] = "SVG beam that traces an animated gradient path between two DOM elements.",
    ["BlurFade"] = "Motion primitive: blur + fade-in on mount or when in view.",
    ["BorderBeam"] = "Animated gradient border beam effect for hero elements.",
    ["BottomNav"] = "Mobile-first bottom navigation bar with icon items.",
    ["Breadcrumb"] = "Hierarchical page path with separator characters.",
    ["Button"] = "Versatile button with variants, sizes, icons, and loading states.",
    ["Calendar"] = "Date picker calendar grid with single, range, and multi-select modes.",
    ["Card"] = "Flexible container with header, content, and footer slots.",
    ["Carousel"] = "Slide-based content rotator with autoplay and keyboard nav.",
    ["Cascader"] = "Multi-level dropdown for hierarchical selection.",
    ["Center"] = "Flexbox helper that centers its children on both axes.",
    ["Chart"] = "Declarative chart wrapper over ECharts — 30+ types supported.",
    ["Checkbox"] = "Binary input with indeterminate state and accessible label.",
    ["Chip"] = "Compact removable tag, optionally toggleable.",
    ["Code"] = "Inline or block monospace code snippet with optional copy button.",
    ["Terminal"] = "Terminal output viewer: styled lines, safe ANSI colours, command blocks with state, line numbers, auto-scroll and copy.",
    ["Collapsible"] = "Single expandable region with animated height transition.",
    ["ColorPicker"] = "Hue + saturation/value picker with hex input.",
    ["Combobox"] = "Searchable select with filtering, custom values, and grouping.",
    ["Command"] = "Command palette — keyboard-driven finder for actions.",
    ["Container"] = "Responsive max-width wrapper with consistent page padding.",
    ["ContextMenu"] = "Right-click menu tied to a container element.",
    ["DataGrid"] = "Enterprise grid: sort, filter, inline edit, multi-level group (client + server), pin, virtualize, export.",
    ["DataTable"] = "Table with sorting, pagination, and row selection built in.",
    ["DatePicker"] = "Calendar popover for picking a single date or range.",
    ["DateTimePicker"] = "Combined date + time picker with timezone awareness.",
    ["Delta"] = "Trend indicator showing delta value with up/down arrow + color.",
    ["Descriptions"] = "Key-value pair list for read-only entity details.",
    ["DiffViewer"] = "Line-by-line text diff in a monospace block: computes the diff from old and new text or takes precomputed lines, with added/removed tinting, markers, line numbers and screen reader labels.",
    ["RewriteDiff"] = "Review a rewrite word by word: diffs the original against a suggestion at word and punctuation boundaries, with accept or reject per change, Accept all, Reject all and Undo.",
    ["LogViewer"] = "Scrollable, filterable log: timestamps, colour-coded levels, search with highlighting, level filters, auto-scroll, expandable exception and property detail, virtualization and an items provider.",
    ["Dialog"] = "Modal dialog with header, content, footer, and focus trap.",
    ["Drawer"] = "Slide-up sheet for mobile-first contextual content.",
    ["DropdownMenu"] = "Menu button with items, separators, submenus, and checkboxes.",
    ["EmptyState"] = "Illustrated placeholder for empty lists with call-to-action.",
    ["FileUpload"] = "Drag-and-drop file dropzone with progress and validation.",
    ["Filter"] = "Composable faceted filter builder with chips.",
    ["Filters"] = "Filter builder: attribute, condition and value edited inside the chip, an editor per value kind, a query tree an API can consume.",
    ["Flex"] = "Flexbox wrapper exposing direction, gap, align, justify as props.",
    ["Form"] = "EditForm wrapper with styled validation, field groups, and submit state.",
    ["Grid"] = "CSS grid wrapper with columns + gap as props.",
    ["Heading"] = "Semantic h1-h6 heading with Lumeo typographic scale.",
    ["HoverCard"] = "Popover that opens on hover for rich previews.",
    ["Icon"] = "Icon wrapper — renders the built-in LumeoIcons set (Lucide-derived) or any IconSource natively.",
    ["IconPicker"] = "Popover with a searchable, virtualized icon grid — pack-agnostic, works with any Lumeo.Icons.* pack.",
    ["Identicon"] = "Deterministic symmetric pattern drawn from a string (name, e-mail, ID) as inline SVG; theme palette, size scale, currentColor mode, and Avatar last-fallback.",
    ["Image"] = "Image with lazy-loading, loading skeleton, and error fallback.",
    ["ImageCompare"] = "Before/after slider comparison for two images.",
    ["InplaceEditor"] = "Click-to-edit text/number field that swaps in an input.",
    ["Input"] = "Styled text input with label, prefix/suffix, icons, error state.",
    ["InputMask"] = "Masked input for phone numbers, dates, and custom patterns.",
    ["Kanban"] = "Drag-and-drop board with swimlanes.",
    ["Kbd"] = "Keyboard shortcut glyph — renders <kbd> with styling.",
    ["KpiCard"] = "Dashboard KPI tile showing value, label, and trend.",
    ["Label"] = "Form label that links to a control via for/id.",
    ["Link"] = "Styled anchor with underline + color variants.",
    ["List"] = "Ordered/unordered list with Lumeo typographic styling.",
    ["Map"] = "Interactive geographic map powered by MapLibre GL — markers, polylines, polygons, circles, arcs, heatmaps, legend overlays, and popups; CARTO vector basemaps, no API key required.",
    ["MapMarker"] = "Declarative marker child for Map: latitude, longitude, optional custom icon and rich popup content.",
    ["MapHeatmap"] = "Heatmap layer child for Map: renders a density overlay from a collection of (lat, lon, intensity) points.",
    ["MapLegend"] = "Legend overlay container for Map — shows a titled list of color-keyed labels inside the map viewport.",
    ["MapLegendItem"] = "Single color-swatch + label row inside a MapLegend.",
    ["MapPopup"] = "Stand-alone popup anchored to a geographic coordinate inside Map — toggled via IsOpen, independent of any marker.",
    ["MapArc"] = "Great-circle arc drawn between two coordinates on Map, with animated dash-draw effect.",
    ["MapCircle"] = "Filled circle layer on Map defined by center coordinates and radius in meters.",
    ["MapPolygon"] = "Filled polygon layer on Map defined by an ordered list of coordinate vertices.",
    ["MapPolyline"] = "Polyline layer on Map connecting an ordered list of coordinate points.",
    ["Confetti"] = "Burst of colored particles on demand via imperative Fire() method.",
    ["Dock"] = "macOS-style icon dock with cursor-proximity magnification.",
    ["HoldButton"] = "Press-and-hold-to-confirm button with a sweeping fill, smooth early-release drain and a drawn check.",
    ["MarkingMenu"] = "Radial pie menu over a surface: press-and-hold to browse, or flick in a direction to select blind.",
    ["PhotoStraighten"] = "Photo-levelling dial: drag or flick a ruler to straighten a photo, with auto-zoom and a thirds grid.",
    ["Envelope"] = "A tinted sleeve with a double-sided card that pulls out on hover, slides free on click and flips in 3D; compose it from parts or use one of five ready-made designs.",
    ["TearTicket"] = "A perforated ticket whose stub tears off by hand: paper bridges stretch and snap one by one, the stub drops away, and the ticket tilts toward the cursor.",
    ["ReceiptPrinter"] = "A thermal printer that feeds a receipt out line by line, lets you tear it off, and prints just the receipt on paper; items and totals or your own lines, culture-aware amounts.",
    ["SpinViewer"] = "Draggable 3D turntable viewer for glTF/GLB models with momentum, autoplay, pinned hotspots, a tick ring and a contact shadow.",
    ["OrbitingIcons"] = "Items orbiting a centre point on a circular path, kept upright, with optional ring, direction, pause on hover and nested rings; pure CSS.",
    ["FolderFloat"] = "A folder whose notes spring out into a floating cloud on hover or press, then drift, collide and can be dragged and thrown in a zero-gravity world; keyboard operable.",
    ["Shredder"] = "A list with a paper shredder at the bottom: drag a row into the slit and it is cut into curling strips; reorder by drag or keyboard, loop and auto-play modes.",
    ["FocusLens"] = "A movable magnifier over an image that bends the picture near its rim; follows mouse, touch and keyboard.",
    ["TextPath"] = "Text flowing along a curved SVG path (circle, arc, wave or your own), optionally scrolling and looping; read once by screen readers.",
    ["SplitFlapText"] = "Mechanical split-flap board that flips through its drum of characters to each new phrase, with stagger, cascade order and reduced-motion support.",
    ["Keycaps"] = "Mechanical keycaps that type out text with springy presses; type, wave or combo animation, real keyboard presses and click to press.",
    ["CodeMorph"] = "A code window that morphs between snippets token by token: kept tokens glide to their new spot, removed ones fade out, new ones fade in.",
    ["ArcList"] = "A list of titles that turns along an arc beside a crossfading preview, with wheel, drag, keyboard and optional autoplay.",
    ["FanHover"] = "Decks of cards that fan open on hover or focus while neighbouring decks fall back; pure CSS with an optional tap-to-open on touch.",
    ["ClickStack"] = "A stack of cards you click through: the front card dissolves towards you and the rest step forward with a stagger.",
    ["StoryPlayer"] = "Tap-through stories: segmented progress bars, tap halves to go back or forward, hold to pause, swipe, video slides, soft blur, slide or cube transitions and Ken Burns drift.",
    ["MorphingDock"] = "Icon dock that springs open into the panel of the selected item and resizes as you switch between panels, with a spring built from stiffness and damping.",
    ["CenterFlow"] = "A central hub with pulses travelling along curved links to two to fourteen surrounding nodes, in, out or both ways; hover lights a route, click sends a pulse.",
    ["NetworkGraph"] = "A hub-centred node graph with auto-placement on rings, an orbit layout that turns and stops on hover, light flowing along links and arrow-key navigation between connected nodes.",
    ["Pipeline"] = "A workflow graph where steps run as data flows between them: layered DAG layout, horizontal or vertical, edges that fill, a border beam on running steps and a live-announced step list.",
    ["MoodSlider"] = "Feedback slider from 0 to 100 with a drawn face whose brows, eyelids, mouth, cheeks and skin colour change with the value; keyboard and touch.",
    ["PatternLock"] = "Draw-through-the-dots unlock pad with skipped-dot logic, success and error feedback, keyboard control and a server-check mode.",
    ["RubberStamp"] = "A document with approve and reject buttons; a rubber stamp drops in perspective and leaves an uneven ink impression with the date, and can be withdrawn.",
    ["Marquee"] = "Infinitely scrolling horizontal band of children.",
    ["MorphPopover"] = "Button that morphs into a feedback-form panel and back, with a sending state and a thank-you pill.",
    ["MegaMenu"] = "Full-width dropdown for site-wide navigation with columns.",
    ["BranchedMenu"] = "Collapsible menu whose sections branch from a vertical trunk with curved lines; an accent line traces from the trunk to the selected entry.",
    ["Mention"] = "Textarea that suggests people or tags after a trigger such as @ or #; several triggers, async search, option template.",
    ["MentionText"] = "Shows text written in a Mention with each @name marked or linked, line breaks kept; MentionText.Parse finds the mentions.",
    ["Menubar"] = "Horizontal menubar with File/Edit-style dropdowns.",
    ["NavigationMenu"] = "Top-level site nav with animated dropdown panels.",
    ["NumberInput"] = "Numeric input with stepper buttons and locale formatting.",
    ["NumberTicker"] = "Animated count-up from zero to target number.",
    ["PageFlip"] = "A book of pages turned by dragging the corner, with two-page spreads, keyboard turning and a single-page layout on narrow screens.",
    ["OtpInput"] = "One-time password input, auto-advances between boxes.",
    ["Overlay"] = "Low-level backdrop primitive for custom popovers and modals.",
    ["Pagination"] = "Page number bar with prev/next and configurable ranges.",
    ["PasswordInput"] = "Password field with show/hide toggle and strength meter.",
    ["PickList"] = "Two-column shuttle picker — move items between lists.",
    ["PopConfirm"] = "Inline 'are you sure?' popover attached to a trigger.",
    ["Popover"] = "Positionable floating panel with anchor and arrow.",
    ["Progress"] = "Linear progress bar with determinate + indeterminate modes.",
    ["PromptInput"] = "Multiline AI prompt textarea with submit + keyboard shortcuts.",
    ["QRCode"] = "Renders a QR code SVG for a string payload.",
    ["RadioGroup"] = "Grouped radio buttons with horizontal or vertical layout.",
    ["Rating"] = "Star rating input with half-star support.",
    ["ReasoningDisplay"] = "Collapsible chain-of-thought block for AI reasoning traces.",
    ["Resizable"] = "Draggable splitter for resizable panel layouts.",
    ["Result"] = "Full-page success/error/info status screen with actions.",
    ["RichTextEditor"] = "WYSIWYG editor wrapping TipTap with Lumeo styling.",
    ["CodeEditor"] = "Source-code editor wrapping CodeMirror 6 with on-demand language packs, dark/light/auto theming, and line numbers.",
    ["Scheduler"] = "Calendar and agenda scheduler with month, week, day, N-day, agenda, resource and resource-timeline views.",
    ["Spreadsheet"] = "Spreadsheet with formulas, several sheets, cell formatting, keyboard and touch selection, clipboard, undo and redo, written in .NET with no other package.",
    ["ScrollArea"] = "Styled custom scrollbar container.",
    ["Scrollspy"] = "Highlights the nav item matching the current scroll section.",
    ["Segmented"] = "Pill-shaped tab-like single-select control.",
    ["Select"] = "Native-feeling styled dropdown with search and groups.",
    ["Separator"] = "Horizontal or vertical dividing rule.",
    ["Sheet"] = "Slide-in side panel from left/right/top/bottom.",
    ["ShimmerButton"] = "Button with animated shimmer border beam.",
    ["Sidebar"] = "Collapsible app sidebar with groups, menu, and trigger.",
    ["Skeleton"] = "Pulsing placeholder block for loading states.",
    ["Slider"] = "Range slider with single and dual thumb modes.",
    ["Sortable"] = "Drag-and-drop reorderable list.",
    ["Spacer"] = "Flex-grow spacer that pushes siblings apart.",
    ["SparkCard"] = "Small dashboard card with an inline sparkline chart.",
    ["Sparkline"] = "Inline SVG trend chart primitive — line, area, or bars for tables and KPI strips.",
    ["SlideToConfirm"] = "Slide-to-confirm track with a draggable thumb for irreversible actions.",
    ["Sparkles"] = "Decorative sparkle particle animation.",
    ["SpoilerText"] = "Inline text hidden under drifting particles until clicked; the particles scatter from the click point.",
    ["LiquidGauge"] = "Usage meter filled with liquid that ripples, sloshes on change and bubbles; draggable or read-only.",
    ["SpeedDial"] = "Floating action button that fans out sub-actions.",
    ["Spinner"] = "Indeterminate loading spinner with size variants.",
    ["Splitter"] = "Resizable split pane for horizontal/vertical layouts.",
    ["Stack"] = "Vertical flex wrapper with gap prop.",
    ["Statistic"] = "Big-number statistic display with label and unit.",
    ["Countdown"] = "Counts down to a date and time in whole seconds: boxes, inline or flip appearance, selectable units that roll into the next, localized labels, a completion callback and an accessible timer name.",
    ["RelativeTime"] = "A <time> element worded relative to now (\"3 minutes ago\", \"in 2 hours\") that stays current; localized with plural forms, Jalali dates under fa, absolute dates past a threshold and a full-date tooltip.",
    ["VideoEmbed"] = "Responsive video player: YouTube and Vimeo links become embeds (youtube-nocookie), direct files play in a video element, other hosts only via an AllowedEmbedHosts opt-in (sandboxed), http(s) only.",
    ["StatusDot"] = "Inline coloured status dot with an optional label: theme variants, soft glow, pulse (reduced-motion safe), uppercase micro-label and live-region mode.",
    ["Steps"] = "Numbered step indicator for wizards and progress flows.",
    ["StreamingText"] = "Token-by-token streaming text renderer for AI responses.",
    ["Switch"] = "Toggle switch for boolean settings.",
    ["Table"] = "Minimal styled HTML table with header, row, cell components.",
    ["PivotGrid"] = "Cross-tab / pivot table that summarizes flat data into rows x columns x aggregated measures.",
    ["Tabs"] = "Tabbed content with keyboard nav and animated active indicator.",
    ["TagInput"] = "Input that turns entries into removable tag chips.",
    ["Text"] = "Paragraph text with size, color, weight props.",
    ["TextReveal"] = "Word-by-word reveal animation on scroll.",
    ["Textarea"] = "Multiline text input with auto-resize option.",
    ["ThemeSwitcher"] = "Color-scheme picker that writes to ThemeService.",
    ["ThemeToggle"] = "Dark/light mode toggle button.",
    ["TimePicker"] = "Time-of-day picker with 12h/24h formats.",
    ["Timeline"] = "Vertical event timeline with icons and connectors.",
    ["Toast"] = "Notification toast — renders from ToastService queue.",
    ["Toggle"] = "Two-state button with pressed/unpressed styling.",
    ["ToggleGroup"] = "Group of toggles with single or multiple selection.",
    ["ToolCallCard"] = "AI tool-invocation card showing call + result.",
    ["Tooltip"] = "Hover/focus tooltip with arrow and configurable placement.",
    ["Tour"] = "Multi-step spotlight onboarding tour.",
    ["Transfer"] = "Dual-list transfer picker — left/right with arrows.",
    ["TreeSelect"] = "Select input with a hierarchical tree dropdown.",
    ["TreeView"] = "Hierarchical tree with expand/collapse and selection.",
    ["OrgChart"] = "Org chart: a hierarchy of cards joined by pure-CSS connector lines, top-down or left-to-right, with optional collapsible branches and keyboard tree navigation.",
    ["Watermark"] = "Repeating diagonal watermark overlay.",
};

// Heuristic for additional CSS classes we care about in components.
var themedClassPatterns = new[]
{
    "bg-primary", "bg-primary-foreground", "bg-secondary", "bg-secondary-foreground",
    "bg-background", "bg-foreground", "bg-muted", "bg-muted-foreground",
    "bg-accent", "bg-accent-foreground", "bg-destructive", "bg-destructive-foreground",
    "bg-card", "bg-popover", "bg-border", "bg-input", "bg-ring",
    "text-primary", "text-primary-foreground", "text-secondary", "text-secondary-foreground",
    "text-foreground", "text-background", "text-muted", "text-muted-foreground",
    "text-accent", "text-accent-foreground", "text-destructive", "text-destructive-foreground",
    "text-card-foreground", "text-popover-foreground",
    "border-border", "border-input", "border-primary", "border-destructive",
    "ring-ring", "ring-primary", "ring-destructive",
    "fill-primary", "fill-destructive",
};

var cssVarMap = new Dictionary<string, string>
{
    ["bg-primary"] = "--color-primary",
    ["bg-primary-foreground"] = "--color-primary-foreground",
    ["bg-secondary"] = "--color-secondary",
    ["bg-secondary-foreground"] = "--color-secondary-foreground",
    ["bg-background"] = "--color-background",
    ["bg-foreground"] = "--color-foreground",
    ["bg-muted"] = "--color-muted",
    ["bg-muted-foreground"] = "--color-muted-foreground",
    ["bg-accent"] = "--color-accent",
    ["bg-accent-foreground"] = "--color-accent-foreground",
    ["bg-destructive"] = "--color-destructive",
    ["bg-destructive-foreground"] = "--color-destructive-foreground",
    ["bg-card"] = "--color-card",
    ["bg-popover"] = "--color-popover",
    ["bg-border"] = "--color-border",
    ["bg-input"] = "--color-input",
    ["bg-ring"] = "--color-ring",
    ["text-primary"] = "--color-primary",
    ["text-primary-foreground"] = "--color-primary-foreground",
    ["text-secondary"] = "--color-secondary",
    ["text-secondary-foreground"] = "--color-secondary-foreground",
    ["text-foreground"] = "--color-foreground",
    ["text-background"] = "--color-background",
    ["text-muted"] = "--color-muted",
    ["text-muted-foreground"] = "--color-muted-foreground",
    ["text-accent"] = "--color-accent",
    ["text-accent-foreground"] = "--color-accent-foreground",
    ["text-destructive"] = "--color-destructive",
    ["text-destructive-foreground"] = "--color-destructive-foreground",
    ["text-card-foreground"] = "--color-card-foreground",
    ["text-popover-foreground"] = "--color-popover-foreground",
    ["border-border"] = "--color-border",
    ["border-input"] = "--color-input",
    ["border-primary"] = "--color-primary",
    ["border-destructive"] = "--color-destructive",
    ["ring-ring"] = "--color-ring",
    ["ring-primary"] = "--color-primary",
    ["ring-destructive"] = "--color-destructive",
    ["fill-primary"] = "--color-primary",
    ["fill-destructive"] = "--color-destructive",
};

// Known component names (we infer from directory). Used to detect cross-component deps.
// Walk every satellite root so cross-package deps resolve correctly.
var componentDirs = uiRoots
    .Where(Directory.Exists)
    .SelectMany(root => Directory.GetDirectories(root))
    // (The SchedulerViews filter that used to live here is gone: those views now live
    // in UI/Scheduler/, so they are part of that component's vendored file list rather
    // than a component of their own. They were public API that `lumeo add scheduler`
    // never delivered — the same gap the RRULE parser hit, one directory wider.)
    .OrderBy(d => Path.GetFileName(d), StringComparer.OrdinalIgnoreCase)
    .ToArray();
var knownComponentNames = componentDirs.Select(Path.GetFileName).Where(n => !string.IsNullOrEmpty(n)).Select(n => n!).ToHashSet(StringComparer.OrdinalIgnoreCase);

// Validation: surface orphan entries in the hand-maintained maps. The Motion
// satellite once had 30+ entries in componentToPackage for components whose
// UI dirs hadn't been added to src/Lumeo.Motion/UI/ yet — those entries
// looked like real components in code review but produced no registry rows.
// Mapping a non-existent name is usually a typo or a stale aspirational
// entry, so it fails the run with an actionable list (a component also exists when it
// is a <Name>.razor sub-component file anywhere under a UI/ tree, e.g. MapMarker).
var orphans = Lumeo.RegistryGen.StaleMapEntries.Find(
    componentToPackage.Keys.Concat(categoryMap.Keys).Concat(descriptions.Keys),
    Lumeo.RegistryGen.StaleMapEntries.DiscoverExistingNames(uiRoots));
if (orphans.Length > 0)
{
    Console.Error.WriteLine($"[registry-gen] ERROR: {Lumeo.RegistryGen.StaleMapEntries.Format(orphans)}");
    foreach (var o in orphans) Console.Error.WriteLine($"  - {o}");
    return 1;
}

var components = new SortedDictionary<string, object?>(StringComparer.OrdinalIgnoreCase);

// ── Per-component test-coverage scan ─────────────────────────────────────────
// Surfaces "what has been tested" into the registry so the docs can show devs a
// coverage badge per component. Computed from the REAL test sources, so it can
// never drift: dedicated bUnit tests under tests/Lumeo.Tests/Components/<name>/,
// the browser E2E suite, and the universal render-contract test. Coverage flags
// are derived from objective signals in the test text (aria-/role= assertions,
// KeyDown/Arrow keys, Click/InvokeAsync/Change events, *ScaleTests, E2E refs);
// the tier (0 smoke .. 4 e2e) is derived deterministically from those flags.
var testsComponentsDir = Path.Combine(repoRoot, "tests", "Lumeo.Tests", "Components");
// Test sources are BOTH .cs and bUnit .razor files (Accordion/RadioGroup etc. use
// `Render(@<Component>…)` in *.razor) — scanning only .cs misses them entirely.
static bool IsTestSource(string f)
{
    var n = f.Replace('\\', '/');
    if (n.Contains("/obj/") || n.Contains("/bin/")) return false;
    return n.EndsWith(".cs", StringComparison.OrdinalIgnoreCase)
        || n.EndsWith(".razor", StringComparison.OrdinalIgnoreCase);
}
var e2eDir = Path.Combine(repoRoot, "tests", "Lumeo.Tests.E2E");
var e2eCorpus = Directory.Exists(e2eDir)
    ? Directory.EnumerateFiles(e2eDir, "*.*", SearchOption.AllDirectories)
        .Where(IsTestSource)
        .Select(f => (file: Path.GetFileName(f), text: File.ReadAllText(f)))
        .ToArray()
    : Array.Empty<(string file, string text)>();
// Components the universal contract test cannot smoke-render (generics) or silently
// skips (registry-name != class name) — mirrors ComponentContractTests' own lists.
var contractExcluded = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    { "Form", "PickList", "Sortable", "TreeView", "DataGrid", "DataTable", "OrgChart" };
var contractSkipped = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    { "Resizable", "Overlay", "Sidebar", "Filter", "Progress" };

// Full unit-test corpus (every .cs under tests/Lumeo.Tests). Used so a component
// tested in a SHARED file — e.g. Accordion/RadioGroup are a11y-tested in
// Components/A11yPolish/ rather than a dedicated folder — still gets credit.
var unitTestsRoot = Path.Combine(repoRoot, "tests", "Lumeo.Tests");
var allUnitTests = Directory.Exists(unitTestsRoot)
    ? Directory.EnumerateFiles(unitTestsRoot, "*.*", SearchOption.AllDirectories)
        .Where(IsTestSource)
        .Select(f => (path: f, text: File.ReadAllText(f)))
        .ToArray()
    : Array.Empty<(string path, string text)>();

Dictionary<string, object?> ComputeTestCoverage(string componentName)
{
    var dir = Path.Combine(testsComponentsDir, componentName);
    var dirPrefix = dir + Path.DirectorySeparatorChar;
    var files = Directory.Exists(dir)
        ? Directory.EnumerateFiles(dir, "*.*", SearchOption.AllDirectories)
            .Where(IsTestSource)
            .ToArray()
        : Array.Empty<string>();
    var dedicatedText = string.Concat(files.Select(File.ReadAllText));
    var testCount = System.Text.RegularExpressions.Regex.Matches(dedicatedText, @"^\s*\[(Fact|Theory)", System.Text.RegularExpressions.RegexOptions.Multiline).Count;

    // Shared/sibling test files OUTSIDE the dedicated folder (and not the universal
    // contract test) that actually RENDER this component — credit their signals too.
    // Built from the SAME regex PerComponentEnricher's tests[] scan uses (via
    // ComponentTestSignals) — this used to be its own, narrower copy that never
    // learned the namespace/alias-qualified generic form (`Render<Lumeo.X>`), so a
    // related file counted in tests[] could silently be invisible to this
    // testCoverage.relatedFiles stat (e.g. Spinner's A11yPolishTests.cs calling
    // `ctx.Render<Lumeo.Spinner>()`) — CodeRabbit, PR #356 round-2.
    var renders = Lumeo.RegistryGen.ComponentTestSignals.BuildRendersRegex(componentName);
    var relatedFiles = allUnitTests
        .Where(t => !t.path.StartsWith(dirPrefix, StringComparison.OrdinalIgnoreCase)
                    && !t.path.Contains("ComponentContractTests", StringComparison.OrdinalIgnoreCase)
                    && renders.IsMatch(t.text))
        .Select(t => Path.GetFileName(t.path))
        .Distinct()
        .OrderBy(x => x, StringComparer.Ordinal)
        .ToArray();
    var relatedText = string.Concat(allUnitTests
        .Where(t => !t.path.StartsWith(dirPrefix, StringComparison.OrdinalIgnoreCase)
                    && !t.path.Contains("ComponentContractTests", StringComparison.OrdinalIgnoreCase)
                    && renders.IsMatch(t.text))
        .Select(t => t.text));

    var text = dedicatedText + relatedText;
    bool Has(string pattern) => System.Text.RegularExpressions.Regex.IsMatch(text, pattern);
    var hasA11y = Has(@"aria-|role=|GetAttribute\(""(aria|role)");
    // A dedicated *KeyboardTests file is a deliberate keyboard audit even when the
    // component is a native element whose keys the browser handles (those tests
    // assert the affordances — real <button>, no tabindex override — instead of
    // dispatching KeyDown, so the content regex alone would miss them). BUT some
    // *KeyboardTests files document the OPPOSITE finding — a deliberate NEGATIVE
    // audit proving the component has NO keyboard equivalent at all (e.g.
    // PullToRefreshKeyboardTests) — and proving an absence still has to mention
    // KeyDown/KeyboardEventArgs/"Enter" in the assertion that dispatches the key
    // and catches the resulting exception, which would otherwise flip hasKeyboard
    // true for the exact opposite reason the file exists. Such files opt out with
    // an explicit "[keyboard-gap]" marker near the class doc, which this scanner
    // respects by excluding that file from BOTH the filename shortcut and the
    // content regex below — leaving the a11y matrix honest (Codex/CodeRabbit, PR
    // #356 round-2). Every OTHER signal (hasA11y, hasBehavior, hasScale, ...)
    // still credits the marked file normally; only the keyboard signal is opted
    // out, because that is the one specific claim the marker disputes.
    var keyboardFiles = files.Where(f => !File.ReadAllText(f).Contains("[keyboard-gap]", StringComparison.Ordinal)).ToArray();
    var keyboardText = string.Concat(keyboardFiles.Select(File.ReadAllText)) + relatedText;
    var hasKeyboard = keyboardFiles.Any(f => Path.GetFileName(f).Contains("KeyboardTests", StringComparison.OrdinalIgnoreCase))
                      || System.Text.RegularExpressions.Regex.IsMatch(keyboardText, @"KeyDown|KeyboardEventArgs|Arrow(Up|Down|Left|Right)|""Enter""|""Escape""|""Home""|""End""");
    var hasBehavior = Has(@"\.Click\(|InvokeAsync|Changed|OnClick|Toggle|SetParametersAndRender|\.Change\(|Input\(");
    var hasScale = files.Any(f => Path.GetFileName(f).Contains("ScaleTests", StringComparison.OrdinalIgnoreCase))
                   || Has(@"1_000_000|Millions|100_000");
    // Credit an E2E test only when it actually NAVIGATES to the component's docs
    // route (/components/<kebab>) — a precise signal that the test exercises this
    // component, not merely mentions its name in a comment.
    var routeKebab = ToKebabCase(componentName);
    var e2eFiles = e2eCorpus
        .Where(e => System.Text.RegularExpressions.Regex.IsMatch(
            e.text, $@"/components/{System.Text.RegularExpressions.Regex.Escape(routeKebab)}(?![a-z0-9-])"))
        .Select(e => e.file)
        .Distinct()
        .OrderBy(x => x, StringComparer.Ordinal)
        .ToArray();
    var hasE2E = e2eFiles.Length > 0;

    var contract = contractExcluded.Contains(componentName) ? "excluded"
        : contractSkipped.Contains(componentName) ? "skipped"
        : "smoke";
    var hasAnyTest = files.Length > 0 || relatedFiles.Length > 0;
    // Render is covered if the component has dedicated/shared tests OR the contract
    // test smoke-renders it (i.e. it's not excluded/skipped without any test).
    var hasRender = hasAnyTest || contract == "smoke";

    // A real-browser E2E is the top tier by definition (it exercises behaviour an
    // assertion regex can't always name — e.g. pointer drag via Mouse.Down/Move/Up).
    int tier = hasE2E ? 4
        : (hasA11y && (hasKeyboard || hasBehavior)) ? 3
        : hasBehavior ? 2
        : hasAnyTest ? 1
        : 0;

    return new Dictionary<string, object?>
    {
        ["tier"] = tier,
        ["files"] = files.Length,
        ["tests"] = testCount,
        ["relatedFiles"] = relatedFiles.Length,
        ["render"] = hasRender,
        ["behavior"] = hasBehavior,
        ["a11y"] = hasA11y,
        ["keyboard"] = hasKeyboard,
        ["scale"] = hasScale,
        ["e2e"] = hasE2E,
        ["e2eFiles"] = e2eFiles,
        ["contract"] = contract,
    };
}

// Pre-pass: map every type DECLARED in a component's files (nested enums / records / contexts /
// static helpers) to that component's kebab key. The main loop uses this to add the type-level
// dependencies the markup <Tag> scan can't see — e.g. a [Parameter] of type Button.ButtonPressEffect,
// a static DataGridRowKeys.KeyFor(...) call, or Lumeo.Delta.DeltaFormat.
var typeToComponent = new Dictionary<string, string>(StringComparer.Ordinal);
foreach (var dir in componentDirs)
{
    var cName = Path.GetFileName(dir);
    if (string.IsNullOrEmpty(cName)) continue;
    var cKey = ToKebabCase(cName);
    foreach (var f in Directory.EnumerateFiles(dir, "*.*", SearchOption.AllDirectories))
    {
        if (!f.EndsWith(".cs", StringComparison.OrdinalIgnoreCase) && !f.EndsWith(".razor", StringComparison.OrdinalIgnoreCase)) continue;
        string txt; try { txt = File.ReadAllText(f); } catch { continue; }
        foreach (Match tm in Regex.Matches(txt, @"\b(?:public|internal)\s+(?:sealed\s+|abstract\s+|static\s+|partial\s+|readonly\s+)*(?:class|record|struct|enum|interface)\s+([A-Z][A-Za-z0-9_]*)"))
            typeToComponent[tm.Groups[1].Value] = cKey;   // last writer wins; harmless for the eject (a referenced type maps to a real owner)
    }
}

foreach (var dir in componentDirs)
{
    var name = Path.GetFileName(dir);
    if (string.IsNullOrEmpty(name)) continue;

    // Resolve which package this component lives in, based on which uiRoot the
    // dir came from — used to compute the relative file paths (registry stores
    // paths relative to the package's src dir so `lumeo add` knows where to fetch).
    var packageRoot = uiRoots.First(r => dir.StartsWith(r, StringComparison.OrdinalIgnoreCase));
    var packageSrcRoot = Path.GetDirectoryName(packageRoot)!; // e.g. src/Lumeo.Charts

    var componentKey = ToKebabCase(name);
    var files = Directory
        .EnumerateFiles(dir, "*.*", SearchOption.AllDirectories)
        .Where(p => p.EndsWith(".razor", StringComparison.OrdinalIgnoreCase)
                    || p.EndsWith(".cs", StringComparison.OrdinalIgnoreCase))
        .Select(p => NormalizePath(Path.GetRelativePath(packageSrcRoot, p)))
        // Sort the NORMALIZED forward-slash relative path, not the raw absolute OS
        // path. Sorting absolute paths ordered differently on Windows (\ separators,
        // C:\ root) than on Linux (/), so any multi-directory component (e.g. Chart,
        // whose files span UI/Chart and subfolders) emitted its file list in a
        // platform-dependent order and tripped the registry-freshness CI gate.
        .OrderBy(p => p, StringComparer.Ordinal)
        .ToList();

    // Spreadsheet's data model, formula engine and exporters live in Model/, Engine/ and Export/ beside UI/ (the
    // component cannot compile without them), so they belong to its vendored file list.
    if (string.Equals(name, "Spreadsheet", StringComparison.Ordinal))
    {
        foreach (var extra in new[] { "Model", "Engine", "Export" })
        {
            var extraDir = Path.Combine(packageSrcRoot, extra);
            if (!Directory.Exists(extraDir)) continue;
            files.AddRange(Directory.EnumerateFiles(extraDir, "*.cs", SearchOption.AllDirectories)
                .Select(p => NormalizePath(Path.GetRelativePath(packageSrcRoot, p))));
        }
        files = files.OrderBy(p => p, StringComparer.Ordinal).ToList();
    }

    // Scan for cssVars, dependencies, and package dependencies
    var cssVars = new HashSet<string>(StringComparer.Ordinal);
    var deps = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
    var packageDeps = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
    var contentBlob = new System.Text.StringBuilder();   // all of this component's source, for type-ref dep detection
    // Per-component "gotcha" callouts (#87.5): one-line non-obvious-behaviour
    // notes authored as <gotcha>...</gotcha> anywhere in a .razor file. Order
    // is preserved (file order, then source order) and duplicates dropped.
    var gotchas = new List<string>();
    var seenGotchas = new HashSet<string>(StringComparer.Ordinal);

    // External NuGet packages this satellite package declares (e.g. Mammoth, ClosedXML, QuestPDF). A
    // component gets one in its packageDependencies only if its vendored source actually references it
    // (checked per file below) — NOT just because the satellite project lists it, since export-only
    // libs like ClosedXML/QuestPDF aren't used by the base grid component's source.
    var satExtPackages = System.Array.Empty<string>();
    if (Path.GetFileName(packageSrcRoot) is { Length: > 0 } satNm && satNm.StartsWith("Lumeo", StringComparison.Ordinal))
    {
        var satCsproj = Directory.EnumerateFiles(packageSrcRoot, "*.csproj").FirstOrDefault();
        if (satCsproj is not null)
            satExtPackages = Regex.Matches(File.ReadAllText(satCsproj), @"<PackageReference\s+Include=""([^""]+)""")
                .Select(m => m.Groups[1].Value)
                .Where(p => !p.StartsWith("Microsoft.", StringComparison.Ordinal)
                         && !p.StartsWith("Lumeo", StringComparison.Ordinal)
                         && !p.Contains("SourceLink", StringComparison.OrdinalIgnoreCase))
                .Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
    }

    foreach (var file in files)
    {
        // file path is relative to packageSrcRoot (e.g. src/Lumeo.Charts).
        var abs = Path.Combine(packageSrcRoot, file.Replace('/', Path.DirectorySeparatorChar));
        string content;
        // Normalize CRLF -> LF so extracted text (gotchas, etc.) is identical
        // whether the repo is checked out with LF (Linux/CI) or CRLF (Windows
        // autocrlf) — otherwise the registry's string contents drift per platform.
        try { content = File.ReadAllText(abs).Replace("\r\n", "\n").Replace("\r", "\n"); }
        catch { continue; }
        contentBlob.Append(content).Append('\n');

        foreach (var cls in themedClassPatterns)
        {
            if (content.Contains(cls, StringComparison.Ordinal) && cssVarMap.TryGetValue(cls, out var v))
                cssVars.Add(v);
        }
        // radius
        if (Regex.IsMatch(content, @"\brounded(-(none|sm|md|lg|xl|2xl|3xl|full))?\b"))
            cssVars.Add("--radius");
        // Satellite external package actually referenced by THIS file's vendored source (precise:
        // an export-only lib a component never touches isn't pulled in).
        foreach (var satPkg in satExtPackages)
            if (content.Contains(satPkg + ".", StringComparison.Ordinal)
                || content.Contains("using " + satPkg, StringComparison.Ordinal))
                packageDeps.Add(satPkg);
        // Dependencies: only for .razor, match `<OtherComponent` where OtherComponent is a known sibling.
        if (file.EndsWith(".razor", StringComparison.OrdinalIgnoreCase))
        {
            // Gotcha callouts (#87.5): <gotcha>...</gotcha>, inner text trimmed.
            // Singleline so multi-word / wrapped content matches across newlines.
            foreach (Match gm in Regex.Matches(content, @"<gotcha>(.*?)</gotcha>", RegexOptions.Singleline))
            {
                var note = gm.Groups[1].Value.Trim();
                if (!string.IsNullOrWhiteSpace(note) && seenGotchas.Add(note))
                    gotchas.Add(note);
            }

            // Strip comments first so a `<Tag>` that appears ONLY in a Razor comment (@* … *@), an HTML
            // comment (<!-- … -->), or a C# block comment doesn't become a false dependency — e.g. a
            // `<Label For>` inside a Checkbox comment was marking Checkbox as depending on `label`.
            // NOTE: line comments (//) are deliberately NOT stripped here — markup attribute values
            // routinely contain `//` (e.g. https:// URLs), and stripping to end-of-line would drop real
            // `<Tag>` deps that follow on the same line (false negatives are worse than false positives).
            var markupScan = Regex.Replace(content, @"@\*[\s\S]*?\*@|<!--[\s\S]*?-->|/\*[\s\S]*?\*/", " ");
            // The negative lookbehind rejects C# GENERICS (Codex review of the
            // view-relocation PR, P2): a real Razor tag never has an identifier
            // character immediately before its "<", while a generic always does.
            // "Array.Empty<List<Block>>()" contains the literal text "<List", which
            // registered `list` as a dependency and would make
            // `lumeo add scheduler --vendor` copy an unrelated component. This only
            // began to matter once .cs files moved into a scanned UI folder.
            var matches = Regex.Matches(markupScan, @"(?<![A-Za-z0-9_])<([A-Z][A-Za-z0-9]*)\b");
            foreach (Match m in matches)
            {
                var tag = m.Groups[1].Value;
                if (string.Equals(tag, name, StringComparison.OrdinalIgnoreCase)) continue;
                // direct component folder match
                if (knownComponentNames.Contains(tag))
                {
                    deps.Add(ToKebabCase(tag));
                    continue;
                }
                // component whose parent folder starts with tag prefix (e.g. DialogTrigger -> Dialog)
                var parent = knownComponentNames
                    .Where(n => tag.StartsWith(n, StringComparison.OrdinalIgnoreCase) && tag.Length > n.Length)
                    .OrderByDescending(n => n.Length)
                    .FirstOrDefault();
                if (parent != null && !string.Equals(parent, name, StringComparison.OrdinalIgnoreCase))
                    deps.Add(ToKebabCase(parent));
            }
        }

        // Type-level dependency the markup scan can't see: form controls consume the Form
        // component's cascading FormFieldContext via [CascadingParameter] (they never render
        // <FormField>), so a FormFieldContext reference in any of a component's files implies a
        // dependency on `form`. Precise — only form-integrated controls match. Without it they
        // vendor with no FormFieldContext type and fail to compile standalone.
        if (content.Contains("FormFieldContext") && !string.Equals(name, "Form", StringComparison.OrdinalIgnoreCase))
            deps.Add("form");

        // Same class of gap for the overlay host: a component that drives overlays IMPERATIVELY via
        // IOverlayService (e.g. ConfirmButton -> Overlay.ShowAlertDialogAsync) never renders
        // <OverlayProvider> in its own markup, so the <Tag> scan above can't see that it needs the
        // host mounted somewhere in the tree. Standalone/eject vendors only a component's declared
        // dependencies, so without this the overlay host silently never gets vendored and a project
        // that only has (say) ConfirmButton installed loses the NuGet-provided OverlayProvider type
        // entirely once the package is stripped — the app fails to compile (or, if OverlayProvider
        // was never added at all, ShowAlertDialogAsync's Task simply never completes) (Codex P2).
        if (content.Contains("IOverlayService") && !string.Equals(name, "Overlay", StringComparison.OrdinalIgnoreCase))
            deps.Add("overlay");
    }

    // Type-level dependencies the markup <Tag> scan can't see: a reference to ANOTHER component's
    // declared type — a nested enum (Button.ButtonPressEffect), a cascading context, or a static
    // helper (DataGridRowKeys, Lumeo.Delta.DeltaFormat). Word-boundary match against the
    // type->component map from the pre-pass so the consumer vendors the owner too.
    var typeRefBlob = contentBlob.ToString();
    // Strip comments before the type-ref scan so doc-comment references such as
    // <see cref="TabsLayout"/> in <remarks> blocks don't create false-positive deps.
    // Heuristic regex strip — not a full parser: does not handle // inside string or
    // char literals, but that is rare in Blazor source and the false-positive risk
    // from those is negligible compared to the XML-doc false-positives we're fixing.
    // Block comments (/* … */) first, then line/XML-doc comments (// to end-of-line).
    // NOTE: contentBlob and the per-file `content` stored in the registry are untouched.
    var typeRefBlobStripped = Regex.Replace(typeRefBlob, @"/\*[\s\S]*?\*/", " ");
    typeRefBlobStripped = Regex.Replace(typeRefBlobStripped, @"//[^\n]*", " ");
    foreach (var kv in typeToComponent)
        if (!string.Equals(kv.Value, componentKey, StringComparison.OrdinalIgnoreCase)
            && Regex.IsMatch(typeRefBlobStripped, $@"\b{Regex.Escape(kv.Key)}\b"))
            deps.Add(kv.Value);

    // Sensible defaults when a component has no themed class usage.
    if (cssVars.Count == 0) cssVars.Add("--color-foreground");

    var category = categoryMap.TryGetValue(name, out var cat) ? cat : "Utility";
    var description = descriptions.TryGetValue(name, out var d) ? d : $"{InsertSpaces(name)} component.";

    var subcategory = SubcategoryInferrer.Infer(name, category);
    // Whether this component has a real docs page in docs/Lumeo.Docs/Pages/Components/.
    // Catalog uses this to skip rendering cards that would 404 on click. Match the
    // page filename CASE-INSENSITIVELY: the component name's casing ("QRCode") can
    // differ from the page file ("QrCodePage.razor"), which under a case-sensitive
    // filesystem (Linux CI) made File.Exists return false and wrongly hid the card.
    var componentsPagesDir = Path.Combine(repoRoot, "docs", "Lumeo.Docs", "Pages", "Components");
    bool PageFileExists(string dir, string fileName) =>
        Directory.Exists(dir) && Directory.EnumerateFiles(dir, "*.razor")
            .Any(f => string.Equals(Path.GetFileName(f), fileName, StringComparison.OrdinalIgnoreCase));
    var hasDocsPage = PageFileExists(componentsPagesDir, $"{name}Page.razor")
                      || PageFileExists(Path.Combine(componentsPagesDir, "Charts"), $"{name}ChartPage.razor");
    var entry = new Dictionary<string, object?>
    {
        ["name"] = name,
        ["category"] = category,
        ["subcategory"] = subcategory,
        ["description"] = description,
        ["thumbnail"] = $"/preview-cards/{ToKebabCase(name)}.webp",
        ["hasDocsPage"] = hasDocsPage,
        // Resolution order:
        //   1. Explicit componentToPackage override (legacy / cross-cutting cases).
        //   2. Derived from the satellite folder name — anything under
        //      src/Lumeo.Foo/UI/ maps to "Lumeo.Foo" automatically, so adding a
        //      new satellite needs no edit here.
        //   3. Fallback "Lumeo" (core).
        ["nugetPackage"] = componentToPackage.TryGetValue(name, out var pkg)
            ? pkg
            : (Path.GetFileName(packageSrcRoot) is { Length: > 0 } folder && folder.StartsWith("Lumeo.", StringComparison.Ordinal)
                ? folder
                : "Lumeo"),
        ["files"] = files,
        ["dependencies"] = deps.OrderBy(x => x, StringComparer.Ordinal).ToArray(),
        ["packageDependencies"] = packageDeps.OrderBy(x => x, StringComparer.OrdinalIgnoreCase).ToArray(),
        ["cssVars"] = cssVars.OrderBy(x => x, StringComparer.Ordinal).ToArray(),
        ["gotchas"] = gotchas.ToArray(),
        ["registryUrl"] = $"https://lumeo.nativ.sh/registry/{componentKey}.json",
        ["testCoverage"] = ComputeTestCoverage(name),
    };
    // Components slated for removal (CS0618 [Obsolete] in source). Emitted only when true so
    // every other registry entry stays byte-identical.
    if (name == "Gantt") entry["deprecated"] = true;
    components[componentKey] = entry;
}

// Satellite wwwroot assets (echarts-interop.js, map.js, …) per package. These are
// NOT in any component's `files` list (they ship as static web assets via the
// satellite NuGet package), so `lumeo add --vendor` needs them enumerated here to
// copy them into the consumer's wwwroot/_content/<package>/. Keyed by package name
// (the satellite src folder, e.g. "Lumeo.Charts"); paths are relative to that root.
var satelliteAssets = new SortedDictionary<string, object?>(StringComparer.OrdinalIgnoreCase);
foreach (var pkgDir in Directory.EnumerateDirectories(Path.Combine(repoRoot, "src")))
{
    // Satellites only — NOT core "Lumeo" (its assets ship via the prebuilt-asset
    // flow, not --vendor). Explicit prefix check, because the Windows "Lumeo.*"
    // glob also matches the extensionless "Lumeo" folder (DOS .* quirk) while Linux
    // does not — that divergence would break the CI registry-freshness gate.
    if (!Path.GetFileName(pkgDir).StartsWith("Lumeo.", StringComparison.Ordinal)) continue;
    var wwwroot = Path.Combine(pkgDir, "wwwroot");
    if (!Directory.Exists(wwwroot)) continue;
    var assets = Directory.EnumerateFiles(wwwroot, "*", SearchOption.AllDirectories)
        .Where(f => !f.EndsWith(".LEGAL.txt", StringComparison.OrdinalIgnoreCase))
        .Select(f => "wwwroot/" + Path.GetRelativePath(wwwroot, f).Replace('\\', '/'))
        .OrderBy(p => p, StringComparer.Ordinal)
        .ToArray();
    if (assets.Length > 0) satelliteAssets[Path.GetFileName(pkgDir)] = assets;
}

// The runtime manifest: the shared C# substrate + overlay host the CLI vendors verbatim (Lumeo
// namespace) for NuGet-free / standalone projects. Derived from the source tree so it never drifts.
var (runtimeFiles, runtimeComponents) = RuntimeManifestBuilder.Build(Path.Combine(repoRoot, "src", "Lumeo"));

var root = new Dictionary<string, object>
{
    ["$schema"] = "https://lumeo.nativ.sh/registry-schema.json",
    ["version"] = lumeoVersion,
    ["generated"] = DateTime.UtcNow.ToString("O"),
    ["components"] = components,
    ["satelliteAssets"] = satelliteAssets,
    ["runtime"] = new Dictionary<string, object>
    {
        ["files"] = runtimeFiles,
        ["components"] = runtimeComponents,
    },
};

var jsonOpts = new JsonSerializerOptions
{
    WriteIndented = true,
    Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
};
// Normalise CRLF→LF inside serialized string values so the registry is
// byte-identical regardless of the host OS. JsonSerializer escapes a CR/LF that
// lives in a value (mdSummary, descriptions, scraped examples) as \r\n; on Windows
// those come from Environment.NewLine, so a Windows-generated registry never
// matched a Linux regen and tripped the registry-freshness CI gate. Replacing the
// 4-char escape "\r\n" with "\n" only touches genuine CRLF escapes — it cannot
// match an escaped backslash sequence like "\\r\\n", so example code is untouched.
var json = JsonSerializer.Serialize(root, jsonOpts).Replace("\\r\\n", "\\n");
File.WriteAllText(outputPath, json, new UTF8Encoding(false));

// Also write the copy the MCP server bundles + ships. Previously this was only
// synced by the MCP's npm `prebuild` (sync-registry.mjs), so whenever nobody ran
// `npm run build` the committed tools/lumeo-mcp/src/registry.json drifted (it sat a
// month / 149-vs-163 components behind) — a real "MCP is not up to date" bug.
// Writing it here keeps it in lockstep with every regen, and the CI freshness gate
// covers this path too.
var mcpRegistryPath = Path.Combine(repoRoot, "tools", "lumeo-mcp", "src", "registry.json");
if (Directory.Exists(Path.GetDirectoryName(mcpRegistryPath)!))
{
    File.WriteAllText(mcpRegistryPath, json, new UTF8Encoding(false));
    Console.WriteLine($"Wrote registry copy to {mcpRegistryPath}");
}

Console.WriteLine($"Wrote {components.Count} components to {outputPath}");

// ─────── Second pass: full Razor parameter schema → components-api.json ───────
// Consumed by tools/lumeo-mcp so Claude Code gets full schema for ALL components,
// not just the ~30 hand-curated ones.
var componentsApiPath = Path.Combine(repoRoot, "tools", "lumeo-mcp", "src", "components-api.json");

ComponentsApiEmitter.ComponentMeta MetaFor(string name)
{
    var category = categoryMap.TryGetValue(name, out var cat) ? cat : "Utility";
    var description = descriptions.TryGetValue(name, out var desc) ? desc : $"{InsertSpaces(name)} component.";
    var subcategory = SubcategoryInferrer.Infer(name, category);
    var pkg = componentToPackage.TryGetValue(name, out var p) ? p : "Lumeo";

    // Pull files + cssVars from what we already computed in the registry pass.
    var key = ToKebabCase(name);
    if (components.TryGetValue(key, out var entryObj) && entryObj is Dictionary<string, object?> entry)
    {
        var files = entry.TryGetValue("files", out var f) && f is List<string> fl ? fl.ToArray() : Array.Empty<string>();
        var cssVars = entry.TryGetValue("cssVars", out var cv) && cv is string[] cva ? cva : Array.Empty<string>();
        return new ComponentsApiEmitter.ComponentMeta(name, category, subcategory, description, pkg, files, cssVars);
    }
    return new ComponentsApiEmitter.ComponentMeta(name, category, subcategory, description, pkg, Array.Empty<string>(), Array.Empty<string>());
}

try
{
    ComponentsApiEmitter.Emit(
        outputPath: componentsApiPath,
        componentDirs: componentDirs,
        uiRoots: uiRoots,
        metaResolver: MetaFor,
        logger: Console.Error,
        version: lumeoVersion,
        repoRoot: repoRoot);
}
catch (Exception ex)
{
    Console.Error.WriteLine($"[components-api] FAILED to emit: {ex.Message}");
    Console.Error.WriteLine(ex.StackTrace);
    return 2;
}

// ─────── Third pass: per-component JSON files for shadcn-style /registry/<key>.json ───────
// The registryUrl field on every component in registry.json points at
//   https://lumeo.nativ.sh/registry/<key>.json
// We now actually emit those files. Each one is self-contained: catalog
// metadata + full Razor parameter schema (params, enums, records, events,
// sub-components). Consumers can fetch a single component without paging
// through the monolithic registry.
//
// Output goes to docs/Lumeo.Docs/wwwroot/registry/ only — Cloudflare Pages
// serves it as https://lumeo.nativ.sh/registry/<key>.json.
// Before rc.40 we ALSO wrote to src/Lumeo/wwwroot/registry/ so the Razor
// SDK would auto-pack the snippets into Lumeo.nupkg as static web assets.
// That added ~3.9 MB to every consumer's package download for a payload
// that NEVER reached their browser — the CLI fetches from the CDN, not
// from _content/Lumeo/registry/. rc.40 drops the duplicate.
try
{
    var apiJson = File.ReadAllText(componentsApiPath, Encoding.UTF8);
    var apiDoc = JsonSerializer.Deserialize<JsonElement>(apiJson);
    var apiComponents = apiDoc.GetProperty("components");

    var perComponentDirs = new[]
    {
        Path.Combine(repoRoot, "docs", "Lumeo.Docs", "wwwroot", "registry"),
    };
    foreach (var dir in perComponentDirs) Directory.CreateDirectory(dir);

    var perComponentCount = 0;
    foreach (var (key, entryObj) in components)
    {
        if (entryObj is not Dictionary<string, object?> entry) continue;

        // Build per-component payload by merging catalog + api schema.
        var payload = new Dictionary<string, object?>(entry, StringComparer.Ordinal)
        {
            ["$schema"] = "https://lumeo.nativ.sh/registry-component-schema.json",
            ["key"] = key,
        };

        // Drop the self-referential URL inside the per-component file —
        // the consumer already knows the URL they fetched it from.
        payload.Remove("registryUrl");

        // Merge in the API schema if we have one for this component.
        if (apiComponents.ValueKind == JsonValueKind.Object)
        {
            // components-api.json is keyed by component name (PascalCase).
            var name = entry.TryGetValue("name", out var n) ? n?.ToString() : null;
            if (name is not null && apiComponents.TryGetProperty(name, out var apiEntry))
            {
                payload["api"] = JsonSerializer.Deserialize<JsonElement>(apiEntry.GetRawText());
                PerComponentEnricher.Enrich(payload, key, name, repoRoot, apiEntry, knownComponentNames, Console.Error);
            }
        }

        var perJson = JsonSerializer.Serialize(payload, jsonOpts).Replace("\\r\\n", "\\n"); // normalise CRLF→LF (see root serialize above)
        foreach (var dir in perComponentDirs)
        {
            File.WriteAllText(Path.Combine(dir, key + ".json"), perJson, new UTF8Encoding(false));
        }
        perComponentCount++;
    }

    Console.Error.WriteLine($"[per-component] Wrote {perComponentCount} component files to {string.Join(" + ", perComponentDirs.Select(d => Path.GetRelativePath(repoRoot, d)))}");
}
catch (Exception ex)
{
    Console.Error.WriteLine($"[per-component] FAILED to emit: {ex.Message}");
    Console.Error.WriteLine(ex.StackTrace);
    return 3;
}

// ─────── Fourth pass: cdn-deps.json ──────────────────────────────────────────
// Written to two locations:
//   1) docs/Lumeo.Docs/wwwroot/registry/cdn-deps.json  — served by Cloudflare Pages as
//      https://lumeo.nativ.sh/registry/cdn-deps.json (CLI remote fallback, docs site reads it at runtime)
//   2) src/Lumeo/registry/cdn-deps.json                — bundled into Lumeo.nupkg as a static web asset
//      so the CLI can read it from the assembly's embedded resources when offline.
try
{
    var cdnDepsPayload = new Dictionary<string, object>
    {
        ["version"] = "1.0",
        ["generated"] = DateTime.UtcNow.ToString("O"),
        ["deps"] = CdnDeps.All.Select(d => new Dictionary<string, string>
        {
            ["key"]     = d.Key,
            ["package"] = d.Package,
            ["version"] = d.Version,
            ["url"]     = d.Url,
            ["owner"]   = d.Owner,
        }).ToArray(),
    };

    var cdnDepsJson = JsonSerializer.Serialize(cdnDepsPayload, jsonOpts).Replace("\\r\\n", "\\n"); // normalise CRLF→LF (see root serialize above)

    var cdnDepsOutputDirs = new[]
    {
        Path.Combine(repoRoot, "docs", "Lumeo.Docs", "wwwroot", "registry"),
        Path.Combine(repoRoot, "src", "Lumeo", "registry"),
    };

    foreach (var dir in cdnDepsOutputDirs)
    {
        Directory.CreateDirectory(dir);
        File.WriteAllText(Path.Combine(dir, "cdn-deps.json"), cdnDepsJson, new UTF8Encoding(false));
    }

    Console.WriteLine($"Wrote cdn-deps.json ({CdnDeps.All.Length} deps) to {string.Join(" + ", cdnDepsOutputDirs.Select(d => Path.GetRelativePath(repoRoot, d)))}");
}
catch (Exception ex)
{
    Console.Error.WriteLine($"[cdn-deps] FAILED to emit: {ex.Message}");
    Console.Error.WriteLine(ex.StackTrace);
    return 4;
}

return 0;

// --- Helpers ---

static string? FindRepoRoot(string start)
{
    var dir = new DirectoryInfo(start);
    while (dir is not null)
    {
        if (File.Exists(Path.Combine(dir.FullName, "Lumeo.slnx"))) return dir.FullName;
        dir = dir.Parent;
    }
    return null;
}

static string ReadLockstepVersion(string repoRoot)
{
    var propsPath = Path.Combine(repoRoot, "Directory.Build.props");
    var text = File.ReadAllText(propsPath);
    var m = Regex.Match(text, @"<Version>\s*([^<\s]+)\s*</Version>");
    if (!m.Success)
        throw new InvalidOperationException($"No <Version> element found in {propsPath}");
    return m.Groups[1].Value;
}

static string ToKebabCase(string s)
{
    if (string.IsNullOrEmpty(s)) return s;
    var sb = new StringBuilder(s.Length + 4);
    for (int i = 0; i < s.Length; i++)
    {
        var c = s[i];
        if (char.IsUpper(c))
        {
            if (i > 0 && (char.IsLower(s[i - 1]) || (i + 1 < s.Length && char.IsLower(s[i + 1]))))
                sb.Append('-');
            sb.Append(char.ToLowerInvariant(c));
        }
        else sb.Append(c);
    }
    return sb.ToString();
}

static string InsertSpaces(string s)
{
    var sb = new StringBuilder(s.Length + 4);
    for (int i = 0; i < s.Length; i++)
    {
        var c = s[i];
        if (i > 0 && char.IsUpper(c) && !char.IsUpper(s[i - 1])) sb.Append(' ');
        sb.Append(c);
    }
    return sb.ToString();
}

static string NormalizePath(string p) => p.Replace('\\', '/');
