# Lumeo component catalog

All 226 components by category, plus 21 full-page patterns and the 60 theme tokens. Generated from `components-api.json` (`node skills/lumeo/gen-catalog.mjs`).

> This is the **offline fallback**. When the `lumeo-mcp` server is connected, prefer `lumeo_search` / `lumeo_get_component` / `lumeo_get_example` — they give the live, complete per-parameter API.

Satellite packages: a component tagged **[Charts]** needs `Lumeo.Charts`, **[DataGrid]** `Lumeo.DataGrid`, **[Editor]** `Lumeo.Editor`, **[Scheduler]** `Lumeo.Scheduler`, **[Spreadsheet]** `Lumeo.Spreadsheet`, **[Gantt]** `Lumeo.Gantt`, **[Motion]** `Lumeo.Motion`, **[Flow]** `Lumeo.Flow`. Everything else is in core `Lumeo`.

## AI

- **AgentMessageList** — Chat message stream for AI agents with role-based styling. _(sub-components: AgentMessage, AgentMessageAction, AgentMessageActions, AgentMessageBranchNav)_
- **PromptInput** — Multiline AI prompt textarea with submit + keyboard shortcuts.
- **ReasoningDisplay** — Collapsible chain-of-thought block for AI reasoning traces.
- **StreamingText** — Token-by-token streaming text renderer for AI responses.
- **ToolCallCard** — AI tool-invocation card showing call + result.

## Dashboard

- **Bento** — Masonry grid for dashboard tiles and marketing feature layouts. _(sub-components: BentoTile)_
- **Delta** — Trend indicator showing delta value with up/down arrow + color.
- **KpiCard** — Dashboard KPI tile showing value, label, and trend.
- **PickList** — Two-column shuttle picker — move items between lists.
- **SparkCard** — Small dashboard card with an inline sparkline chart.

## Data Display

- **Avatar** — Circular user image with initials fallback and status indicator. _(sub-components: AvatarFallback, AvatarGroup, AvatarImage)_
- **Badge** — Small label for counts, statuses, or category tags.
- **Barcode** — Inline SVG Code 128B barcode renderer (scannable).
- **Calendar** — Date picker calendar grid with single, range, and multi-select modes.
- **Card** — Flexible container with header, content, and footer slots. _(sub-components: CardAction, CardContent, CardDescription, CardFooter, CardHeader, CardTitle)_
- **Chart** **[Charts]** — Declarative chart wrapper over ECharts — 30+ types supported. _(sub-components: AreaChart, BarChart, BoxPlotChart, CalendarHeatmapChart, CandlestickChart, ChartReferenceZone, ChartSkeleton, ChartThreshold, ChartTooltip, DonutChart, EffectScatterChart, FunnelChart, GaugeChart, GeoMapChart, GraphChart, HeatmapChart, LineChart, LiquidFillChart, MixedChart, NightingaleChart, ParallelChart, PictorialBarChart, PieChart, PolarBarChart, RadarChart, RadialChart, SankeyChart, ScatterChart, SunburstChart, ThemeRiverChart, TreeChart, TreemapChart, WaterfallChart, WordCloudChart)_
- **Chip** — Compact removable tag, optionally toggleable. _(sub-components: ChipGroup)_
- **Countdown** — Counts down to a date and time in whole seconds: boxes, inline or flip appearance, selectable units that roll into the next, localized labels, a completion callback and an accessible timer name.
- **CronSchedule** — Visual display of a standard 5-field cron expression: per-field breakdown, a localised plain-language summary and an optional list of upcoming runs. Ships the CronExpression parser.
- **DataGrid** **[DataGrid]** — Enterprise grid: sort, filter, inline edit, multi-level group (client + server), pin, virtualize, export. _(sub-components: DataGridBody, DataGridCell, DataGridColumnDef, DataGridColumnFilter, DataGridColumnGroup, DataGridColumnVisibility, DataGridDetailRow, DataGridFooter, DataGridGroupRow, DataGridHeader, DataGridHeaderCell, DataGridPagination, DataGridRow, DataGridToolbar, DataGridToolbarColumns, DataGridToolbarCopySelected, DataGridToolbarExport, DataGridToolbarFullscreen, DataGridToolbarLayouts, ToolbarContent)_
- **DataTable** **[DataGrid]** — Table with sorting, pagination, and row selection built in. _(sub-components: DataTableSortableHeader)_
- **Descriptions** — Key-value pair list for read-only entity details. _(sub-components: DescriptionsItem)_
- **DiffViewer** — Line-by-line text diff in a monospace block: computes the diff from old and new text or takes precomputed lines, with added/removed tinting, markers, line numbers and screen reader labels.
- **FileManager** — Headless file and folder explorer — folder tree, breadcrumb path, list/grid views, lazy loading, inline rename, context-menu operations.
- **FileViewer** — Universal file preview — auto-detects type from MIME / extension and renders PDF, images, video, audio, Markdown, JSON, CSV, source code (CodeMirror), and plain text inline; unknown types fall back to a download CTA. Pluggable per-kind renderer overrides; auth-aware HttpClient hook.
- **Filter** **[DataGrid]** — Composable faceted filter builder with chips. _(sub-components: FilterPill)_
- **Filters** **[DataGrid]** — Filter builder: attribute, condition and value edited inside the chip, an editor per value kind, a query tree an API can consume. _(sub-components: FilterAdvancedGroup, FilterAdvancedNode, FilterAdvancedRow, FilterBooleanEditor, FilterChip, FilterCombinatorCell, FilterDateEditor, FilterEditorButtons, FilterFieldPicker, FilterMenu, FilterMoveToMenuItems, FilterMultiSelectEditor, FilterNumberEditor, FilterRangeEditor, FilterRowHandle, FilterRuleMenuItems, FilterSelectEditor, FilterTextEditor, FiltersAdvanced, FiltersAdvancedPanel, FiltersBuilder)_
- **FlowCanvas** **[Flow]** — Node/flow editor canvas — templated nodes, SVG edges, pan, pointer-anchored wheel zoom, node drag with snapping, background grid and zoom controls. _(sub-components: FlowBackground, FlowControls, FlowEdgeLayer, FlowGroupNode, FlowHandle, FlowMiniMap, FlowNodeHost, FlowNodeResizer, FlowNodeToolbar, FlowPanel)_
- **Gantt** **[Gantt]** — DEPRECATED, removed in 6.0 — use GanttChart. The legacy SVG timeline (gantt-v2).
- **GanttChart** **[Gantt]** — Project timeline with dependency arrows, milestones, hierarchy tree pane, summary rollups, and a reject/accept/adjust drag commit gate. _(sub-components: GanttArrowLayer, GanttBar, GanttNav, GanttSettingsMenu, GanttSummaryBar, GanttTimeline, GanttTree, GanttZoomControl)_
- **Gauge** — Single-value gauge with radial, arc, and linear variants and threshold colour bands.
- **Identicon** — Deterministic symmetric pattern drawn from a string (name, e-mail, ID) as inline SVG; theme palette, size scale, currentColor mode, and Avatar last-fallback.
- **Image** — Image with lazy-loading, loading skeleton, and error fallback. _(sub-components: ImageGallery)_
- **ImageCompare** — Before/after slider comparison for two images.
- **List** — Ordered/unordered list with Lumeo typographic styling. _(sub-components: ListItem)_
- **LogViewer** — Scrollable, filterable log: timestamps, colour-coded levels, search with highlighting, level filters, auto-scroll, expandable exception and property detail, virtualization and an items provider.
- **Map** **[Maps]** — Interactive geographic map powered by MapLibre GL — markers, polylines, polygons, circles, arcs, heatmaps, legend overlays, and popups; CARTO vector basemaps, no API key required. _(sub-components: MapArc, MapCircle, MapHeatmap, MapLegend, MapLegendItem, MapMarker, MapPolygon, MapPolyline, MapPopup)_
- **OrgChart** — Org chart: a hierarchy of cards joined by pure-CSS connector lines, top-down or left-to-right, with optional collapsible branches and keyboard tree navigation.
- **PdfViewer** **[PdfViewer]** — Inline PDF document viewer powered by pdf.js — page navigation, zoom controls, optional text search, and download.
- **PivotGrid** — Cross-tab / pivot table that summarizes flat data into rows x columns x aggregated measures.
- **QRCode** — Renders a QR code SVG for a string payload.
- **RelativeTime** — A <time> element worded relative to now ("3 minutes ago", "in 2 hours") that stays current; localized with plural forms, Jalali dates under fa, absolute dates past a threshold and a full-date tooltip.
- **RewriteDiff** — Review a rewrite word by word: diffs the original against a suggestion at word and punctuation boundaries, with accept or reject per change, Accept all, Reject all and Undo.
- **Ribbon** — Wraps content and lays a diagonal corner band with a short uppercase label (new, sale, beta); four corners, theme variants, clipped to the wrapper radius.
- **Scheduler** **[Scheduler]** — Calendar and agenda scheduler with month, week, day, N-day, agenda, resource and resource-timeline views. _(sub-components: SchedulerAgendaView, SchedulerMonthView, SchedulerResourceView, SchedulerTimeGridView, SchedulerTimelineView, SchedulerToolbar)_
- **Sparkline** — Inline SVG trend chart primitive — line, area, or bars for tables and KPI strips.
- **Spreadsheet** **[Spreadsheet]** — Spreadsheet with formulas, several sheets, cell formatting, keyboard and touch selection, clipboard, undo and redo, written in .NET with no other package. _(sub-components: ColumnFilterEditor, SpreadsheetDialog, SpreadsheetFormulaBar, SpreadsheetFreezeMenu, SpreadsheetGrid, SpreadsheetSheetTabs, SpreadsheetStatusBar, SpreadsheetStructureHost, SpreadsheetTableFilter, SpreadsheetTableFilterButton, SpreadsheetTableInsertBody, SpreadsheetTableToolbarButton, SpreadsheetToolbar)_
- **Statistic** — Big-number statistic display with label and unit.
- **StatusDot** — Inline coloured status dot with an optional label: theme variants, soft glow, pulse (reduced-motion safe), uppercase micro-label and live-region mode.
- **Steps** — Numbered step indicator for wizards and progress flows. _(sub-components: StepsItem)_
- **Table** — Minimal styled HTML table with header, row, cell components. _(sub-components: TableBody, TableCaption, TableCell, TableEmpty, TableFooter, TableHead, TableHeader, TableRow, TableSkeleton)_
- **Testimonial** — Customer testimonials as a standalone card, a responsive grid or a pure-CSS looping marquee with semantic figure/blockquote markup. _(sub-components: TestimonialGrid, TestimonialMarquee)_
- **Timeline** — Vertical event timeline with icons and connectors. _(sub-components: TimelineItem)_
- **TreeView** — Hierarchical tree with expand/collapse and selection. _(sub-components: TreeViewNode)_
- **UptimeCard** — Status-page card: per-service day bars coloured by status, uptime percentage, date axis and a click-through incident log; Gregorian or Jalali.
- **VideoEmbed** — Responsive video player: YouTube and Vimeo links become embeds (youtube-nocookie), direct files play in a video element, other hosts only via an AllowedEmbedHosts opt-in (sandboxed), http(s) only.
- **Watermark** — Repeating diagonal watermark overlay.

## Drag & Drop

- **Kanban** — Drag-and-drop board with swimlanes. _(sub-components: KanbanCard, KanbanColumn)_
- **Sortable** — Drag-and-drop reorderable list.
- **Transfer** — Dual-list transfer picker — left/right with arrows.

## Feedback

- **Alert** — Inline callout for status, warning, or informational messages.
- **EmptyState** — Illustrated placeholder for empty lists with call-to-action.
- **Progress** — Linear progress bar with determinate + indeterminate modes. _(sub-components: CircularProgress, StepsProgress)_
- **Result** — Full-page success/error/info status screen with actions.
- **RingProgress** — Circular determinate progress ring with optional centre label or custom content.
- **Skeleton** — Pulsing placeholder block for loading states. _(sub-components: SkeletonCard, SkeletonCircle, SkeletonText)_
- **Spinner** — Indeterminate loading spinner with size variants.
- **Toast** — Notification toast — renders from ToastService queue. _(sub-components: ToastAction, ToastClose, ToastDescription, ToastProvider, ToastTitle, ToastViewport)_

## Forms

- **Button** — Versatile button with variants, sizes, icons, and loading states.
- **Cascader** — Multi-level dropdown for hierarchical selection.
- **ChapterRail** — Chapter timeline and scrubber: a segment per chapter, played fill, playhead, hover/focus/drag preview card with thumbnail, snapping to chapter starts.
- **Checkbox** — Binary input with indeterminate state and accessible label.
- **CodeEditor** **[CodeEditor]** — Source-code editor wrapping CodeMirror 6 with on-demand language packs, dark/light/auto theming, and line numbers.
- **ColorPicker** — Hue + saturation/value picker with hex input.
- **Combobox** — Searchable select with filtering, custom values, and grouping. _(sub-components: ComboboxContent, ComboboxCreate, ComboboxEmpty, ComboboxGroup, ComboboxInput, ComboboxItem)_
- **ConfirmButton** — Confirm Button component.
- **CreditCard** — Payment card form: number, expiry, CVV and cardholder name with live formatting, card-type detection and a card picture that follows the fields. UI only; real payments need a PCI-compliant provider.
- **DatePicker** — Calendar popover for picking a single date or range. _(sub-components: DateRangePicker, DateWheelPicker)_
- **DateTimePicker** — Combined date + time picker with timezone awareness.
- **EmojiPicker** — Emoji picker: search over English names and keywords, category tabs, a frequently used list, an optional skin tone and keyboard navigation through the grid.
- **FileUpload** — Drag-and-drop file dropzone with progress and validation.
- **Form** — EditForm wrapper with styled validation, field groups, and submit state. _(sub-components: FormDescription, FormField, FormItem, FormLabel, FormMessage)_
- **IconPicker** — Popover with a searchable, virtualized icon grid — pack-agnostic, works with any Lumeo.Icons.* pack.
- **InplaceEditor** — Click-to-edit text/number field that swaps in an input.
- **Input** — Styled text input with label, prefix/suffix, icons, error state.
- **InputMask** — Masked input for phone numbers, dates, and custom patterns.
- **KeyReveal** — Masked secret with a character-by-character reveal (hold or toggle), a countdown and a copy action that never reads the value from the DOM.
- **Mention** — Textarea that suggests people or tags after a trigger such as @ or #; several triggers, async search, option template.
- **MentionText** — Shows text written in a Mention with each @name marked or linked, line breaks kept; MentionText.Parse finds the mentions.
- **NumberInput** — Numeric input with stepper buttons and locale formatting.
- **OtpInput** — One-time password input, auto-advances between boxes.
- **OverlayForm** — Overlay Form component.
- **PasswordInput** — Password field with show/hide toggle and strength meter.
- **QueryBuilder** — Visual AND/OR predicate-tree builder; serializes to JSON or a LINQ predicate. _(sub-components: QueryBuilderGroup)_
- **RadioGroup** — Grouped radio buttons with horizontal or vertical layout. _(sub-components: RadioGroupCard, RadioGroupItem)_
- **Rating** — Star rating input with half-star support.
- **Reactions** — Emoji reactions on a message: a hover/focus bar of quick reactions, count chips that toggle, and a smile that opens the full emoji panel. The app owns the counts.
- **RichTextEditor** **[Editor]** — WYSIWYG editor wrapping TipTap with Lumeo styling. _(sub-components: AiActionMenu, BubbleMenu, EditorToolbar, TriggerDropdown)_
- **Segmented** — Pill-shaped tab-like single-select control. _(sub-components: SegmentedItem)_
- **Select** — Native-feeling styled dropdown with search and groups. _(sub-components: SelectContent, SelectGroup, SelectItem, SelectLabel, SelectTrigger)_
- **Slider** — Range slider with single and dual thumb modes.
- **Switch** — Toggle switch for boolean settings.
- **TagInput** — Input that turns entries into removable tag chips.
- **Textarea** — Multiline text input with auto-resize option.
- **TimePicker** — Time-of-day picker with 12h/24h formats. _(sub-components: TimeWheelPicker)_
- **Toggle** — Two-state button with pressed/unpressed styling.
- **ToggleGroup** — Group of toggles with single or multiple selection. _(sub-components: ToggleGroupItem)_
- **TreeSelect** — Select input with a hierarchical tree dropdown.
- **TrimRange** — Trim a waveform or clip: two grips and a draggable selection, ruler, start/length/end times and an optional preview that plays only the selection.
- **UploadTrigger** — Upload Trigger component.

## Layout

- **AppShell** — The frame around every page of an app: header, sidebar, main area, optional aside and footer on one grid, with page or main scrolling, four variants, a skip link and a no-JavaScript aside drawer. The sidebar slot is the existing Sidebar. _(sub-components: AppAside, AppBrand, AppFooter, AppHeader, AppMain, AsideToggle)_
- **AspectRatio** — Constrains child content to a fixed width-to-height ratio.
- **Center** — Flexbox helper that centers its children on both axes.
- **Container** — Responsive max-width wrapper with consistent page padding.
- **Flex** — Flexbox wrapper exposing direction, gap, align, justify as props.
- **Grid** — CSS grid wrapper with columns + gap as props.
- **Resizable** — Draggable splitter for resizable panel layouts. _(sub-components: ResizablePanel, ResizablePanelGroup)_
- **ScrollArea** — Styled custom scrollbar container.
- **Separator** — Horizontal or vertical dividing rule.
- **Spacer** — Flex-grow spacer that pushes siblings apart.
- **Stack** — Vertical flex wrapper with gap prop.

## Marketing

- **CTASection** — CTASection component.
- **FeatureGrid** — Feature Grid component.
- **FeatureItem** — Feature Item component.
- **Hero** — Hero component.

## Motion

- **AnimatedBeam** **[Motion]** — SVG beam that traces an animated gradient path between two DOM elements.
- **ArcList** **[Motion]** — A list of titles that turns along an arc beside a crossfading preview, with wheel, drag, keyboard and optional autoplay.
- **BlurFade** **[Motion]** — Motion primitive: blur + fade-in on mount or when in view.
- **BorderBeam** **[Motion]** — Animated gradient border beam effect for hero elements.
- **CenterFlow** **[Motion]** — A central hub with pulses travelling along curved links to two to fourteen surrounding nodes, in, out or both ways; hover lights a route, click sends a pulse.
- **ClickStack** **[Motion]** — A stack of cards you click through: the front card dissolves towards you and the rest step forward with a stagger.
- **CodeMorph** **[Motion]** — A code window that morphs between snippets token by token: kept tokens glide to their new spot, removed ones fade out, new ones fade in.
- **Confetti** **[Motion]** — Burst of colored particles on demand via imperative Fire() method.
- **Dock** **[Motion]** — macOS-style icon dock with cursor-proximity magnification.
- **Envelope** **[Motion]** — A tinted sleeve with a double-sided card that pulls out on hover, slides free on click and flips in 3D; compose it from parts or use one of five ready-made designs. _(sub-components: BoardingPassEnvelope, EnvelopeBack, EnvelopeBadge, EnvelopeBand, EnvelopeBarcode, EnvelopeCard, EnvelopeEmblem, EnvelopeFront, EnvelopeLabel, EnvelopeLiveDot, EnvelopePerforation, EnvelopeSleeve, EnvelopeStamp, EnvelopeStat, EnvelopeStatList, EnvelopeTitle, FolderEnvelope, SmartCardEnvelope, TrainTicketEnvelope, VoucherEnvelope)_
- **FanHover** **[Motion]** — Decks of cards that fan open on hover or focus while neighbouring decks fall back; pure CSS with an optional tap-to-open on touch.
- **FocusLens** **[Motion]** — A movable magnifier over an image that bends the picture near its rim; follows mouse, touch and keyboard.
- **FolderFloat** **[Motion]** — A folder whose notes spring out into a floating cloud on hover or press, then drift, collide and can be dragged and thrown in a zero-gravity world; keyboard operable.
- **HoldButton** **[Motion]** — Press-and-hold-to-confirm button with a sweeping fill, smooth early-release drain and a drawn check.
- **Keycaps** **[Motion]** — Mechanical keycaps that type out text with springy presses; type, wave or combo animation, real keyboard presses and click to press.
- **LiquidGauge** **[Motion]** — Usage meter filled with liquid that ripples, sloshes on change and bubbles; draggable or read-only.
- **MarkingMenu** **[Motion]** — Radial pie menu over a surface: press-and-hold to browse, or flick in a direction to select blind.
- **Marquee** **[Motion]** — Infinitely scrolling horizontal band of children.
- **MoodSlider** **[Motion]** — Feedback slider from 0 to 100 with a drawn face whose brows, eyelids, mouth, cheeks and skin colour change with the value; keyboard and touch.
- **MorphingDock** **[Motion]** — Icon dock that springs open into the panel of the selected item and resizes as you switch between panels, with a spring built from stiffness and damping. _(sub-components: MorphingDockItem)_
- **MorphPopover** **[Motion]** — Button that morphs into a feedback-form panel and back, with a sending state and a thank-you pill.
- **NetworkGraph** **[Motion]** — A hub-centred node graph with auto-placement on rings, an orbit layout that turns and stops on hover, light flowing along links and arrow-key navigation between connected nodes.
- **NumberTicker** **[Motion]** — Animated count-up from zero to target number.
- **OrbitingIcons** **[Motion]** — Items orbiting a centre point on a circular path, kept upright, with optional ring, direction, pause on hover and nested rings; pure CSS.
- **PageFlip** **[Motion]** — A book of pages turned by dragging the corner, with two-page spreads, keyboard turning and a single-page layout on narrow screens.
- **PatternLock** **[Motion]** — Draw-through-the-dots unlock pad with skipped-dot logic, success and error feedback, keyboard control and a server-check mode.
- **PhotoStraighten** **[Motion]** — Photo-levelling dial: drag or flick a ruler to straighten a photo, with auto-zoom and a thirds grid.
- **Pipeline** **[Motion]** — A workflow graph where steps run as data flows between them: layered DAG layout, horizontal or vertical, edges that fill, a border beam on running steps and a live-announced step list.
- **ReceiptPrinter** **[Motion]** — A thermal printer that feeds a receipt out line by line, lets you tear it off, and prints just the receipt on paper; items and totals or your own lines, culture-aware amounts.
- **RubberStamp** **[Motion]** — A document with approve and reject buttons; a rubber stamp drops in perspective and leaves an uneven ink impression with the date, and can be withdrawn.
- **ShimmerButton** **[Motion]** — Button with animated shimmer border beam.
- **Shredder** **[Motion]** — A list with a paper shredder at the bottom: drag a row into the slit and it is cut into curling strips; reorder by drag or keyboard, loop and auto-play modes.
- **SlideToConfirm** **[Motion]** — Slide-to-confirm track with a draggable thumb for irreversible actions.
- **Sparkles** **[Motion]** — Decorative sparkle particle animation.
- **SpinViewer** **[Motion]** — Draggable 3D turntable viewer for glTF/GLB models with momentum, autoplay, pinned hotspots, a tick ring and a contact shadow.
- **SplitFlapText** **[Motion]** — Mechanical split-flap board that flips through its drum of characters to each new phrase, with stagger, cascade order and reduced-motion support.
- **SpoilerText** **[Motion]** — Inline text hidden under drifting particles until clicked; the particles scatter from the click point.
- **StoryPlayer** **[Motion]** — Tap-through stories: segmented progress bars, tap halves to go back or forward, hold to pause, swipe, video slides, soft blur, slide or cube transitions and Ken Burns drift.
- **TearTicket** **[Motion]** — A perforated ticket whose stub tears off by hand: paper bridges stretch and snap one by one, the stub drops away, and the ticket tilts toward the cursor.
- **TextPath** **[Motion]** — Text flowing along a curved SVG path (circle, arc, wave or your own), optionally scrolling and looping; read once by screen readers.
- **TextReveal** **[Motion]** — Word-by-word reveal animation on scroll.

## Navigation

- **Accordion** — Vertically stacked collapsible sections that expand to reveal content. _(sub-components: AccordionContent, AccordionItem, AccordionTrigger)_
- **Affix** — Pins an element to the viewport edge as the user scrolls.
- **AppBar** — Top application bar with start, center, and end slots; sticky and elevated variants.
- **BackToTop** — Floating button that scrolls the page back to the top.
- **BottomNav** — Mobile-first bottom navigation bar with icon items. _(sub-components: BottomNavFab, BottomNavItem)_
- **BranchedMenu** — Collapsible menu whose sections branch from a vertical trunk with curved lines; an accent line traces from the trunk to the selected entry.
- **Breadcrumb** — Hierarchical page path with separator characters. _(sub-components: BreadcrumbEllipsis, BreadcrumbItem, BreadcrumbLink, BreadcrumbList, BreadcrumbPage, BreadcrumbSeparator)_
- **Carousel** — Slide-based content rotator with autoplay and keyboard nav. _(sub-components: CarouselContent, CarouselItem, CarouselNext, CarouselPrevious)_
- **Collapsible** — Single expandable region with animated height transition. _(sub-components: CollapsibleContent, CollapsibleTrigger)_
- **MegaMenu** — Full-width dropdown for site-wide navigation with columns. _(sub-components: MegaMenuGroup, MegaMenuItem, MegaMenuLink, MegaMenuPanel)_
- **Menubar** — Horizontal menubar with File/Edit-style dropdowns. _(sub-components: MenubarCheckboxItem, MenubarContent, MenubarGroup, MenubarItem, MenubarLabel, MenubarMenu, MenubarRadioGroup, MenubarRadioItem, MenubarSeparator, MenubarShortcut, MenubarSub, MenubarSubContent, MenubarSubTrigger, MenubarTrigger)_
- **NavigationMenu** — Top-level site nav with animated dropdown panels. _(sub-components: NavigationMenuContent, NavigationMenuHamburger, NavigationMenuIndicator, NavigationMenuItem, NavigationMenuLink, NavigationMenuList, NavigationMenuMobile, NavigationMenuTrigger, NavigationMenuViewport)_
- **Pagination** — Page number bar with prev/next and configurable ranges. _(sub-components: PaginationContent, PaginationEllipsis, PaginationItem, PaginationNext, PaginationPrevious)_
- **Scrollspy** — Highlights the nav item matching the current scroll section. _(sub-components: ScrollspyLink, ScrollspySection)_
- **SelectionBar** — Bar that shows how many items are selected, hosts the bulk actions and a deselect button; hidden at zero, sticky or fixed, optional More menu for overflowing actions. _(sub-components: SelectionBarAction)_
- **Sidebar** — Collapsible app sidebar with groups, menu, and trigger. _(sub-components: SidebarContent, SidebarFooter, SidebarGroup, SidebarGroupAction, SidebarGroupContent, SidebarGroupLabel, SidebarHeader, SidebarInput, SidebarInset, SidebarMenu, SidebarMenuAction, SidebarMenuBadge, SidebarMenuButton, SidebarMenuItem, SidebarMenuSkeleton, SidebarMenuSub, SidebarMenuSubButton, SidebarMenuSubItem, SidebarProvider, SidebarRail, SidebarSeparator, SidebarTrigger)_
- **SlashMenu** — The "/" menu of note and document editors: a focus-less listbox the host drives with a query and forwarded keys, with groups, shortcuts, emoji glyphs and an empty state.
- **SpeedDial** — Floating action button that fans out sub-actions.
- **Splitter** — Resizable split pane for horizontal/vertical layouts. _(sub-components: SplitterDivider, SplitterPane)_
- **Stepper** — Stateful multi-step wizard with navigation, validation gating, and header indicators. _(sub-components: StepperStep)_
- **Tabs** — Tabbed content with keyboard nav and animated active indicator. _(sub-components: TabsContent, TabsList, TabsTrigger)_
- **Toolbar** — Horizontal toolbar container with separator, spacer, and group sub-components. _(sub-components: ToolbarGroup, ToolbarSeparator, ToolbarSpacer)_

## Overlay

- **AlertDialog** — Modal confirmation dialog that interrupts the user for destructive actions. _(sub-components: AlertDialogAction, AlertDialogCancel, AlertDialogContent, AlertDialogDescription, AlertDialogFooter, AlertDialogHeader, AlertDialogTitle, AlertDialogTrigger)_
- **Command** — Command palette — keyboard-driven finder for actions. _(sub-components: CommandEmpty, CommandGroup, CommandInput, CommandItem, CommandList, CommandSeparator)_
- **ContextMenu** — Right-click menu tied to a container element. _(sub-components: ContextMenuCheckboxItem, ContextMenuContent, ContextMenuGroup, ContextMenuItem, ContextMenuLabel, ContextMenuRadioGroup, ContextMenuRadioItem, ContextMenuSeparator, ContextMenuShortcut, ContextMenuSub, ContextMenuSubContent, ContextMenuSubTrigger, ContextMenuTrigger)_
- **Dialog** — Modal dialog with header, content, footer, and focus trap. _(sub-components: DialogClose, DialogContent, DialogDescription, DialogFooter, DialogHeader, DialogTitle, DialogTrigger)_
- **Drawer** — Slide-up sheet for mobile-first contextual content. _(sub-components: DrawerClose, DrawerContent, DrawerDescription, DrawerFooter, DrawerHeader, DrawerTitle, DrawerTrigger)_
- **DropdownMenu** — Menu button with items, separators, submenus, and checkboxes. _(sub-components: DropdownMenuCheckboxItem, DropdownMenuContent, DropdownMenuGroup, DropdownMenuItem, DropdownMenuLabel, DropdownMenuRadioGroup, DropdownMenuRadioItem, DropdownMenuSeparator, DropdownMenuShortcut, DropdownMenuSub, DropdownMenuSubContent, DropdownMenuSubTrigger, DropdownMenuTrigger)_
- **HoverCard** — Popover that opens on hover for rich previews. _(sub-components: HoverCardContent, HoverCardTrigger)_
- **Overlay** — Low-level backdrop primitive for custom popovers and modals.
- **PopConfirm** — Inline 'are you sure?' popover attached to a trigger.
- **Popover** — Positionable floating panel with anchor and arrow. _(sub-components: PopoverContent, PopoverTrigger)_
- **Sheet** — Slide-in side panel from left/right/top/bottom. _(sub-components: SheetClose, SheetContent, SheetDescription, SheetFooter, SheetHeader, SheetTitle, SheetTrigger)_
- **Tooltip** — Hover/focus tooltip with arrow and configurable placement. _(sub-components: TooltipContent, TooltipTrigger)_
- **Tour** — Multi-step spotlight onboarding tour.
- **Window** — Non-modal draggable and resizable floating panel with minimize and maximize support.

## Typography

- **Code** — Inline or block monospace code snippet with optional copy button.
- **Heading** — Semantic h1-h6 heading with Lumeo typographic scale.
- **Highlighter** — Wraps occurrences of one or more search terms in the text with highlight marks.
- **Link** — Styled anchor with underline + color variants.
- **Terminal** — Terminal output viewer: styled lines, safe ANSI colours, command blocks with state, line numbers, auto-scroll and copy.
- **Text** — Paragraph text with size, color, weight props.

## Utility

- **AudioPlayer** — Audio Player component.
- **ButtonGroup** — Button Group component.
- **ConsentBanner** — Consent Banner component.
- **DensityScope** — Density Scope component.
- **DirectionProvider** — Direction Provider component.
- **DropdownButton** — Dropdown Button component.
- **Field** — Field component. _(sub-components: FieldContent, FieldDescription, FieldError, FieldGroup, FieldLabel, FieldLegend, FieldSeparator, FieldSet, FieldTitle)_
- **Icon** — Icon wrapper — renders the built-in LumeoIcons set (Lucide-derived) or any IconSource natively. _(sub-components: SvgGlyph)_
- **Kbd** — Keyboard shortcut glyph — renders <kbd> with styling.
- **Label** — Form label that links to a control via for/id.
- **PullToRefresh** — Pull To Refresh component.
- **SafeArea** — Safe Area component.
- **SignaturePad** — Signature Pad component.
- **SplitButton** — Split Button component.
- **SwipeActions** — Swipe Actions component.
- **ThemeSwitcher** — Color-scheme picker that writes to ThemeService.
- **ThemeToggle** — Dark/light mode toggle button.
- **TouchRipple** — Touch Ripple component.

## Full-page patterns / blocks

Composed examples built entirely from Lumeo components. Get the full Razor source with `lumeo_get_pattern`.

- **Analytics** (`/blocks/analytics`) — A KPI analytics dashboard with metric overview cards, traffic source breakdown, page views trend, top pages table, device split bars, and geographic distribution.
- **Authentication** (`/blocks/authentication`) — shadcn's Authentication example, ported one to one: a split page with a tinted brand panel and a testimonial on the left, and a create-account form on the right: an email field and a submit button inside a FieldGroup, an 'Or continue with' FieldSeparator, a GitHub button, and the terms line as a FieldDescription. Submitting shows the three-second loading state.
- **Calendar / Scheduling** (`/blocks/calendar`) — A full-featured calendar view with event chips, category filters, a mini-calendar sidebar, upcoming list, and an inline event composer.
- **Chat** (`/blocks/chat`) — A full messaging interface with contact list, conversation view, time-grouped messages, and message input bar.
- **Dashboard** (`/blocks/dashboard`) — shadcn's dashboard-01, ported one to one: the app sidebar with quick-create, documents and a user menu, a site header, four stat cards with trend badges, the interactive visitors chart with a time-range toggle, and the sections table with tabs, column visibility, selection, drag-to-reorder, pagination and a detail drawer.
- **E-Commerce** (`/blocks/ecommerce`) — An e-commerce admin dashboard with KPI cards, revenue chart, recent orders, top products, inventory alerts, and customer segment breakdown.
- **File Manager** (`/blocks/file-manager`) — A Dropbox-inspired file manager with workspace navigation, pinned folders, recent files grid, full file table, and contextual hover actions.
- **Filters** (`/blocks/filters`) — A full faceted-search product browser with a sticky filter sidebar, live category/brand/rating/price/date/stock filters, active chips, and a responsive product grid with favorites.
- **AI Agent Tree** (`/blocks/flow-agent-tree`) — An orchestrator/sub-agent tree on FlowCanvas: named branch labels, inline “+ add tool” buttons on leaf nodes, dashed edges out to the model and its attachments, and a Tidy button that recomputes the whole layout.
- **Automation Workflow** (`/blocks/flow-automation`) — An order-fulfillment automation builder on FlowCanvas: step cards with an owner, a duration and a run-status badge, a Yes/No condition branch, a toolbar and right-click menu on every node, and an inspector that edits the selected step.
- **Growth Impact Map** (`/blocks/flow-impact-map`) — Initiatives feeding metrics feeding a north star on FlowCanvas: edge labels carry each correlation score, nodes are colored by initiative category on both the cards and the minimap, and the inspector shows the selected initiative's metric impact.
- **Data Pipeline** (`/blocks/flow-pipeline`) — A dependency-ordered data pipeline on FlowCanvas: approval gates that cannot be deleted, a Replay-from-here action that animates the run forward stage by stage, and cycle prevention on every new connection.
- **Multi-Step Form Wizard** (`/blocks/form-wizard`) — A polished four-step onboarding wizard with progress steps, real field inputs, preferences, and a review summary before submission.
- **Kanban Board** (`/blocks/kanban`) — A sprint board with polished task cards and native HTML5 drag-and-drop between columns.
- **Mail** (`/blocks/mail`) — shadcn's Mail example, ported one to one: three resizable panes with an account switcher and a folder nav that collapses into an icon rail with tooltips, an inbox list with All and Unread tabs and a search field, and a reading pane with archive, junk, trash, snooze (with a calendar), reply and forward actions and a reply composer. shadcn's 17 sample mails.
- **Music** (`/blocks/music`) — shadcn's Music example, ported one to one: a five-menu Menubar with sub-menus, checkbox and radio items, a library sidebar with a scrolling playlist list, Music and Podcasts tabs, album rows whose covers open a ContextMenu with an Add-to-Playlist sub-menu, and an empty-state placeholder that opens an Add Podcast dialog.
- **Notifications** (`/blocks/notifications`) — A full notification center with tabbed inbox (All / Mentions / Activity / Followers / Security), time-grouped items with unread indicators, preference toggles, and live toast demos.
- **Playground** (`/blocks/playground`) — shadcn's Playground example, ported one to one: the OpenAI-playground layout with a preset combobox, save and share, a view-code dialog and a preset actions menu with its content-filter dialog and delete confirmation; three editing modes as tabs; and a settings column with a model combobox that previews the highlighted model, plus temperature, maximum length and top-p sliders, each explained by a HoverCard.
- **Settings Page** (`/blocks/settings`) — A full settings layout with sidebar navigation, profile, account security, billing, notifications, team management, and danger zone.
- **Social Feed** (`/blocks/social-feed`) — A three-column social media layout with navigation rail, timeline feed with posts and interactions, and a right sidebar with trending topics and follow suggestions.
- **Tasks** (`/blocks/tasks`) — shadcn's Tasks example, ported one to one: a task and issue tracker with a text filter, faceted status and priority filters with counts, sortable and hideable columns, row selection, per-row actions with a label sub-menu, and pagination with a page-size select. Table, Popover, Command and DropdownMenu, on shadcn's 100 sample tasks.

## Theme tokens

The ONLY legal colours. Use as Tailwind-style utilities: `bg-{token}`, `text-{token}`, `border-{token}`, `ring-{token}`, `fill-{token}`. Radius tokens → `rounded-[var(--radius-…)]`. Never raw hex/hsl; never `dark:` prefixes (dark mode swaps the variable values).

- `accent` → `--color-accent`
- `accent-foreground` → `--color-accent-foreground`
- `background` → `--color-background`
- `border` → `--color-border`
- `card` → `--color-card`
- `card-foreground` → `--color-card-foreground`
- `chart-1` → `--color-chart-1`
- `chart-2` → `--color-chart-2`
- `chart-3` → `--color-chart-3`
- `chart-4` → `--color-chart-4`
- `chart-5` → `--color-chart-5`
- `destructive` → `--color-destructive`
- `destructive-foreground` → `--color-destructive-foreground`
- `destructive-light` → `--color-destructive-light`
- `destructive-text` → `--color-destructive-text`
- `foreground` → `--color-foreground`
- `info` → `--color-info`
- `info-foreground` → `--color-info-foreground`
- `info-light` → `--color-info-light`
- `info-text` → `--color-info-text`
- `input` → `--color-input`
- `muted` → `--color-muted`
- `muted-foreground` → `--color-muted-foreground`
- `overlay-backdrop` → `--color-overlay-backdrop`
- `popover` → `--color-popover`
- `popover-foreground` → `--color-popover-foreground`
- `positive` → `--color-positive`
- `positive-foreground` → `--color-positive-foreground`
- `positive-light` → `--color-positive-light`
- `positive-text` → `--color-positive-text`
- `primary` → `--color-primary`
- `primary-foreground` → `--color-primary-foreground`
- `progress-stripe` → `--color-progress-stripe`
- `radius` → `--radius`
- `radius-lg` → `--radius-lg`
- `radius-md` → `--radius-md`
- `radius-sm` → `--radius-sm`
- `radius-xl` → `--radius-xl`
- `rating` → `--color-rating`
- `receipt-ink` → `--color-receipt-ink`
- `receipt-paper` → `--color-receipt-paper`
- `ring` → `--color-ring`
- `secondary` → `--color-secondary`
- `secondary-foreground` → `--color-secondary-foreground`
- `sidebar` → `--color-sidebar`
- `sidebar-accent` → `--color-sidebar-accent`
- `sidebar-accent-foreground` → `--color-sidebar-accent-foreground`
- `sidebar-border` → `--color-sidebar-border`
- `sidebar-foreground` → `--color-sidebar-foreground`
- `sidebar-primary` → `--color-sidebar-primary`
- `sidebar-primary-foreground` → `--color-sidebar-primary-foreground`
- `sidebar-ring` → `--color-sidebar-ring`
- `success` → `--color-success`
- `success-foreground` → `--color-success-foreground`
- `success-light` → `--color-success-light`
- `success-text` → `--color-success-text`
- `warning` → `--color-warning`
- `warning-foreground` → `--color-warning-foreground`
- `warning-light` → `--color-warning-light`
- `warning-text` → `--color-warning-text`
