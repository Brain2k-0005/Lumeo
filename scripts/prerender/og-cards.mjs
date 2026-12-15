// scripts/prerender/og-cards.mjs
//
// Usage: node og-cards.mjs <publish-dir>
//
// Generates one 1280×640 social preview PNG per route using Satori + resvg-js,
// AND injects per-route <meta name="description"> (and og:/twitter: variants)
// extracted from each page's <PageHeader Description="..." /> in Razor source.
//
// For each route in sitemap.xml:
//   1. Read its prerendered HTML for the <title>
//   2. Render an OG card SVG via Satori (flex layout, gradients, typography)
//   3. Rasterize SVG → PNG via @resvg/resvg-js
//   4. Write to <publish-dir>/wwwroot/og/<slug>.png
//   5. Rewrite og:image / twitter:image + description meta tags in the route's index.html

import satori from 'satori';
import { Resvg } from '@resvg/resvg-js';
import TurndownService from 'turndown';
import { JSDOM } from 'jsdom';
import { readFileSync, writeFileSync, mkdirSync, existsSync, readdirSync, statSync } from 'node:fs';
import { join, resolve, dirname } from 'node:path';
import { fileURLToPath } from 'node:url';

const __dirname = dirname(fileURLToPath(import.meta.url));

const publishDir = process.argv[2];
if (!publishDir) {
    console.error('usage: node og-cards.mjs <publish-dir>');
    process.exit(1);
}
const wwwroot = resolve(publishDir, 'wwwroot');
const ogDir = join(wwwroot, 'og');
mkdirSync(ogDir, { recursive: true });

const SITE = 'https://lumeo.nativ.sh';

// Fonts — loaded once. Satori requires explicit font data (no system lookups).
const interRegular = readFileSync(join(__dirname, 'node_modules/@fontsource/inter/files/inter-latin-400-normal.woff'));
const interBold    = readFileSync(join(__dirname, 'node_modules/@fontsource/inter/files/inter-latin-700-normal.woff'));

const sitemapXml = readFileSync(join(wwwroot, 'sitemap.xml'), 'utf8');
const routes = [...sitemapXml.matchAll(/<loc>([^<]+)<\/loc>/g)]
    .map(m => new URL(m[1]).pathname)
    .filter(Boolean);

console.log(`[og-cards] ${routes.length} routes`);

// ----- Build a map of route → description from Razor source -----
//
// Most docs pages declare their copy as <PageHeader Title="..." Description="..." />.
// Harvesting that at CI time gives Google real per-page copy to show in SERP
// snippets instead of the site-wide fallback description.
const pagesDir = resolve(__dirname, '../../docs/Lumeo.Docs/Pages');

function walkRazor(dir) {
    const out = [];
    for (const entry of readdirSync(dir)) {
        const full = join(dir, entry);
        const stat = statSync(full);
        if (stat.isDirectory()) out.push(...walkRazor(full));
        else if (entry.endsWith('.razor')) out.push(full);
    }
    return out;
}

function buildDescriptionMap() {
    const map = {};
    const files = existsSync(pagesDir) ? walkRazor(pagesDir) : [];
    for (const file of files) {
        let content;
        try { content = readFileSync(file, 'utf8'); } catch { continue; }
        // Strip leading BOM if present.
        if (content.charCodeAt(0) === 0xFEFF) content = content.slice(1);

        const pageMatch = content.match(/^@page\s+"([^"]+)"/m);
        if (!pageMatch) continue;
        const route = pageMatch[1];

        // <PageHeader ... Description="..." /> — the attribute can sit on any
        // line relative to the tag, so scan across the element.
        const phMatch = content.match(/<PageHeader\b[^>]*?\bDescription\s*=\s*"([^"]+)"/s);
        if (phMatch) {
            map[route] = phMatch[1].trim();
        }
    }
    return map;
}

const descriptions = buildDescriptionMap();

// Hand-written, one-sentence descriptions for pages that don't use the <PageHeader>
// component (so the harvest above can't see them) and would otherwise fall back to
// the generic category tagline. Same route set as TITLE_OVERRIDES below.
const DESCRIPTION_OVERRIDES = {
    '/docs/cli': 'Install the Lumeo CLI to scaffold components, vendor them as owned source, and apply theme presets from the terminal.',
    '/docs/contributing': 'How to set up the Lumeo repository, understand its structure, and follow the guidelines for tests and pull requests.',
    '/docs/templates': "Scaffold a new Blazor project with Lumeo's dotnet new templates for apps, pages, forms, and components.",
    '/docs/registry': 'Publish a custom component registry so the Lumeo CLI and MCP server can install, search, and generate code against your own components.',
    '/docs/theme-overrides': "Override Lumeo's CSS custom properties globally, per dark/light mode, or per component to customize the theme.",
    '/docs/changelog': 'Release notes for every Lumeo version, grouped into Added, Improved, and Fixed changes.',
    '/docs/form-validation': "Build validated Blazor forms with Lumeo's Form component, EditForm, and DataAnnotations.",
    '/docs/density': "Lumeo's Compact, Comfortable, and Spacious density modes adjust component tightness independently of size.",
    '/components': 'Browse all 164 production-ready Blazor components in the Lumeo library, grouped by category.',
};
for (const [route, desc] of Object.entries(DESCRIPTION_OVERRIDES)) {
    if (!descriptions[route]) descriptions[route] = desc;
}

// ---- Component routes without a PageHeader Description (chart sub-pages, pages
// using bespoke markup, ...) fall back to the registry JSON's own "description"
// field — still real, per-component copy instead of the generic category tagline.
// The PageHeader harvest above always wins when present.
const registryDir = resolve(__dirname, '../../docs/Lumeo.Docs/wwwroot/registry');
for (const route of routes) {
    if (descriptions[route]) continue;
    if (!route.startsWith('/components/')) continue;
    const slug = route.replace(/^\/components\//, '').split('/').pop();
    if (!slug) continue;
    const regPath = join(registryDir, `${slug}.json`);
    if (!existsSync(regPath)) continue;
    try {
        const reg = JSON.parse(readFileSync(regPath, 'utf8'));
        if (reg?.description) descriptions[route] = reg.description;
    } catch { /* malformed/unreadable registry file — generic tagline still applies */ }
}

// ---- Home route: index.html already carries a rich, hand-tuned meta description
// — use it verbatim instead of the generic category tagline, which would
// otherwise clobber it via rewriteMeta() below.
try {
    const homeHtml = readFileSync(join(wwwroot, 'index.html'), 'utf8');
    const homeDescMatch = homeHtml.match(/<meta\s+name="description"\s+content="([^"]*)"/i);
    if (homeDescMatch) {
        descriptions['/'] = homeDescMatch[1]
            .replace(/&mdash;/g, '—').replace(/&ndash;/g, '–')
            .replace(/&amp;/g, '&').replace(/&quot;/g, '"').replace(/&#39;/g, "'");
    }
} catch { /* fall back to the generic tagline below if index.html is missing */ }

console.log(`[og-cards] ${Object.keys(descriptions).length} per-route descriptions extracted`);

function slugFor(route) {
    if (route === '/') return 'home';
    return route.replace(/^\/+|\/+$/g, '').replace(/\//g, '-');
}

function categoryFor(route) {
    if (route.startsWith('/components/charts/')) return { label: 'Chart',    tagline: 'Blazor chart component',            keywordNoun: 'Chart Component',    titleSuffix: 'Blazor Chart | Lumeo' };
    if (route.startsWith('/components/'))         return { label: 'Component', tagline: 'Blazor component documentation',   keywordNoun: 'Blazor Component',   titleSuffix: 'Blazor Component | Lumeo' };
    if (route.startsWith('/blocks/'))             return { label: 'Block',     tagline: 'Copy-paste UI block',              keywordNoun: 'Blazor UI Block',    titleSuffix: 'Blazor UI Block | Lumeo' };
    if (route.startsWith('/docs/'))               return { label: 'Docs',      tagline: 'Lumeo documentation',              keywordNoun: 'Documentation',      titleSuffix: 'Lumeo Documentation' };
    return { label: 'UI Library', tagline: 'Modern Blazor component library', keywordNoun: 'Blazor UI Library', titleSuffix: 'Blazor UI Library | Lumeo' };
}

function extractTitle(html) {
    const m = html.match(/<title>([^<]+)<\/title>/);
    if (!m) return '';
    return m[1]
        .replace(/<!--!-->/g, '')                  // raw Blazor markers
        .replace(/&lt;!--!--&gt;/g, '')            // entity-encoded Blazor markers
        .replace(/&amp;/g, '&').replace(/&quot;/g, '"').replace(/&#39;/g, "'")
        .replace(/\s*[—–-]\s*Lumeo\s*$/i, '')      // trailing " — Lumeo"
        .trim();
}

// Satori JSX-like object-tree template.
function cardTree({ title, subtitle, category }) {
    return {
        type: 'div',
        props: {
            style: {
                width: 1280, height: 640, display: 'flex', flexDirection: 'column',
                justifyContent: 'space-between', padding: '72px 80px',
                fontFamily: 'Inter', color: '#fafafa',
                backgroundColor: '#0a0a0a',
                backgroundImage:
                    'radial-gradient(circle at 18% 22%, rgba(59,130,246,0.26) 0%, rgba(10,10,10,0) 42%),' +
                    'radial-gradient(circle at 85% 80%, rgba(139,92,246,0.22) 0%, rgba(10,10,10,0) 45%)',
            },
            children: [
                // Top row: brand + category pill
                {
                    type: 'div',
                    props: {
                        style: { display: 'flex', justifyContent: 'space-between', alignItems: 'center' },
                        children: [
                            {
                                type: 'div',
                                props: {
                                    style: { display: 'flex', alignItems: 'center', gap: 14, fontSize: 28, fontWeight: 700, letterSpacing: '-0.02em' },
                                    children: [
                                        // Simple Lumeo mark: outer ring + inner dot (as SVG).
                                        {
                                            type: 'svg',
                                            props: {
                                                width: 36, height: 36, viewBox: '0 0 32 32',
                                                xmlns: 'http://www.w3.org/2000/svg',
                                                children: [
                                                    { type: 'circle', props: { cx: 16, cy: 16, r: 9, fill: 'none', stroke: '#fafafa', strokeWidth: 2, opacity: 0.55 } },
                                                    { type: 'circle', props: { cx: 16, cy: 16, r: 3, fill: '#fafafa' } },
                                                ],
                                            },
                                        },
                                        'Lumeo',
                                    ],
                                },
                            },
                            {
                                type: 'div',
                                props: {
                                    style: {
                                        padding: '8px 18px', borderRadius: 999,
                                        backgroundColor: 'rgba(255,255,255,0.08)',
                                        border: '1px solid rgba(255,255,255,0.14)',
                                        fontSize: 15, fontWeight: 500, color: '#d4d4d4',
                                        textTransform: 'uppercase', letterSpacing: '0.1em',
                                    },
                                    children: category,
                                },
                            },
                        ],
                    },
                },

                // Middle: title + subtitle
                {
                    type: 'div',
                    props: {
                        style: { display: 'flex', flexDirection: 'column', gap: 20, maxWidth: 1050 },
                        children: [
                            {
                                type: 'div',
                                props: {
                                    style: { fontSize: 76, fontWeight: 700, lineHeight: 1.02, letterSpacing: '-0.035em', color: '#fafafa' },
                                    children: title,
                                },
                            },
                            {
                                type: 'div',
                                props: {
                                    style: { fontSize: 26, color: '#a3a3a3', lineHeight: 1.4, fontWeight: 400 },
                                    children: subtitle,
                                },
                            },
                        ],
                    },
                },

                // Footer
                {
                    type: 'div',
                    props: {
                        style: { display: 'flex', justifyContent: 'space-between', alignItems: 'center', fontSize: 17, letterSpacing: '0.02em' },
                        children: [
                            { type: 'div', props: { style: { color: '#a3a3a3', fontWeight: 500 }, children: 'lumeo.nativ.sh' } },
                            { type: 'div', props: { style: { color: '#525252' }, children: '130+ components · MIT · .NET 10' } },
                        ],
                    },
                },
            ],
        },
    };
}

function escapeAttr(s) {
    return String(s).replace(/&/g, '&amp;').replace(/"/g, '&quot;').replace(/</g, '&lt;').replace(/>/g, '&gt;');
}

// ---- Breadcrumb trail derived from route path ----
// "/components/button" → [ {name: "Home", url: /}, {name: "Components", url: /components/button}, {name: "Button", url: /components/button} ]
// Using the final route URL for intermediate crumbs (Lumeo has no /components index page).
function breadcrumbs(route, pageTitle) {
    const crumbs = [{ name: 'Home', url: `${SITE}/` }];
    if (route === '/') return crumbs;
    const parts = route.replace(/^\/+|\/+$/g, '').split('/');
    // Intermediate segment label — title-case the slug, e.g. "components" → "Components".
    for (let i = 0; i < parts.length - 1; i++) {
        const seg = parts[i];
        crumbs.push({
            name: seg.split('-').map(s => s[0].toUpperCase() + s.slice(1)).join(' '),
            url: `${SITE}${route}`,
        });
    }
    crumbs.push({ name: pageTitle, url: `${SITE}${route}` });
    return crumbs;
}

// ---- JSON-LD structured data ----
// Choose schema.org type based on route prefix.
function structuredDataFor(route, title, description) {
    const url = `${SITE}${route}`;
    const crumbs = breadcrumbs(route, title);

    const breadcrumbList = {
        '@type': 'BreadcrumbList',
        itemListElement: crumbs.map((c, i) => ({
            '@type': 'ListItem',
            position: i + 1,
            name: c.name,
            item: c.url,
        })),
    };

    // ISO date for datePublished — CI build time is the best approximation we have.
    const today = new Date().toISOString().slice(0, 10);
    const cat = categoryFor(route);
    // Keyword array — helps both Google and LLMs understand topic at a glance.
    const baseKeywords = ['Blazor', 'C#', '.NET', 'UI components', 'component library', 'MIT', 'Lumeo', 'Tailwind CSS'];
    const routeKeywords = cat.label ? [cat.label, `Blazor ${cat.label}`] : [];
    const keywords = [title, ...routeKeywords, ...baseKeywords];

    let primary;
    if (route === '/') {
        primary = {
            '@type': 'SoftwareApplication',
            name: 'Lumeo',
            description,
            applicationCategory: 'DeveloperApplication',
            operatingSystem: 'Cross-platform',
            programmingLanguage: 'C#',
            softwareVersion: '2.0.0',
            license: 'https://opensource.org/licenses/MIT',
            offers: { '@type': 'Offer', price: '0', priceCurrency: 'USD' },
            url,
            author: { '@type': 'Organization', name: 'Lumeo', url: SITE },
            keywords: keywords.join(', '),
        };
    } else if (route.startsWith('/components/') || route.startsWith('/blocks/')) {
        primary = {
            '@type': 'TechArticle',
            headline: title,
            description,
            url,
            image: `${SITE}/og${route === '/' ? '/home' : '/' + slugFor(route)}.png`,
            proficiencyLevel: 'Beginner',
            programmingLanguage: 'C#',
            datePublished: today,
            dateModified: today,
            keywords: keywords.join(', '),
            author: { '@type': 'Organization', name: 'Lumeo', url: SITE },
            publisher: { '@type': 'Organization', name: 'Lumeo', url: SITE, logo: { '@type': 'ImageObject', url: `${SITE}/favicon.ico` } },
            isPartOf: { '@type': 'WebSite', name: 'Lumeo', url: SITE },
            inLanguage: 'en',
        };
    } else {
        primary = {
            '@type': 'WebPage',
            name: title,
            description,
            url,
            datePublished: today,
            dateModified: today,
            keywords: keywords.join(', '),
            isPartOf: { '@type': 'WebSite', name: 'Lumeo', url: SITE },
            inLanguage: 'en',
        };
    }

    return {
        '@context': 'https://schema.org',
        '@graph': [primary, breadcrumbList],
    };
}

// Routes whose title is already a specific, hand-tuned, human-sounding string —
// the generic "{Title} — {category suffix}" pattern below (e.g. "CLI — Lumeo
// Documentation") would just add keyword-stuffed boilerplate on top of it. Given
// verbatim (not derived from the extracted <title>) because extractTitle() strips
// any trailing " — Lumeo", which a couple of these legitimately end with.
// The component count for the /components title comes from the registry the catalog page itself
// counts, so the static title and the page text always agree (#647).
const componentCount = (() => {
    try {
        const reg = JSON.parse(readFileSync(resolve(__dirname, '../../docs/Lumeo.Docs/wwwroot/registry.json'), 'utf8'));
        return Object.keys(reg.components ?? {}).length;
    } catch { return 0; }
})();

const TITLE_OVERRIDES = {
    '/docs/cli': 'Lumeo CLI — Scaffold and Vendor Components from the Terminal',
    '/docs/contributing': 'Contributing to Lumeo — Setup, Tests, and PR Guidelines',
    '/docs/templates': 'Get Started with dotnet new Templates — Lumeo',
    '/docs/registry': 'Build a Custom Component Registry for Lumeo',
    '/docs/theme-overrides': "Overriding Lumeo's Theme Tokens and CSS Variables",
    '/docs/changelog': 'Lumeo Changelog — Release Notes and Version History',
    '/docs/form-validation': 'Form Validation Patterns in Lumeo (EditForm + DataAnnotations)',
    '/docs/density': 'Density Modes — Compact, Comfortable, and Spacious Layouts',
    '/components': componentCount > 0 ? `Browse All ${componentCount} Lumeo Components` : 'Browse All Lumeo Components',
};

// Build a keyword-rich <title>. The stock Blazor <PageTitle> renders as
// "{Name} — Lumeo" which wastes the title tag. Pattern by category:
//   component: "Button — Blazor Component | Lumeo"
//   block:     "Dashboard — Blazor UI Block | Lumeo"
//   docs:      "RTL Support — Lumeo Documentation"
//   root:      unchanged (already hand-tuned in index.html)
function enhancedTitle(route, pageTitle) {
    if (route === '/') return null; // leave the home page's hand-tuned title alone
    if (TITLE_OVERRIDES[route]) return TITLE_OVERRIDES[route]; // already specific — don't suffix it
    const cat = categoryFor(route);
    return `${pageTitle} — ${cat.titleSuffix}`;
}

function rewriteMeta(html, route, slug, title, description) {
    const imgUrl = `${SITE}/og/${slug}.png`;
    const canonicalUrl = `${SITE}${route}`;

    // Title rewrite — long-tail keyword injection.
    const newTitle = enhancedTitle(route, title);
    if (newTitle) {
        const escTitle = escapeAttr(newTitle);
        html = html.replace(/<title>[^<]*<\/title>/i, `<title>${escTitle}</title>`);
        // Also update og:title + twitter:title since those mirror <title>.
        html = html.replace(/(<meta property="og:title" content=")[^"]*(")/i, `$1${escTitle}$2`);
        html = html.replace(/(<meta name="twitter:title" content=")[^"]*(")/i, `$1${escTitle}$2`);
    }

    // og:image + twitter:image
    html = html.replace(/(<meta property="og:image" content=")[^"]+(")/i, `$1${imgUrl}$2`);
    html = html.replace(/(<meta name="twitter:image" content=")[^"]+(")/i, `$1${imgUrl}$2`);

    // Descriptions
    if (description) {
        const esc = escapeAttr(description);
        html = html.replace(/(<meta name="description" content=")[^"]*(")/i, `$1${esc}$2`);
        html = html.replace(/(<meta property="og:description" content=")[^"]*(")/i, `$1${esc}$2`);
        html = html.replace(/(<meta name="twitter:description" content=")[^"]*(")/i, `$1${esc}$2`);
    }

    // og:url — tell platforms the canonical URL for this resource.
    html = html.replace(/(<meta property="og:url" content=")[^"]*(")/i, `$1${canonicalUrl}$2`);

    // og:image:alt — accessibility + crawler signal.
    const altText = `Social preview card for ${title} — Lumeo Blazor component library`;
    const escAlt = escapeAttr(altText);
    if (/og:image:alt/i.test(html)) {
        html = html.replace(/(<meta property="og:image:alt" content=")[^"]*(")/i, `$1${escAlt}$2`);
    } else {
        html = html.replace(/(<meta property="og:image" content="[^"]*"\s*\/?>)/i, `$1\n    <meta property="og:image:alt" content="${escAlt}">`);
    }

    // Canonical <link> — inject after <base href=...> if absent; otherwise rewrite.
    if (/<link\s+rel=["']canonical["']/i.test(html)) {
        html = html.replace(/(<link\s+rel=["']canonical["']\s+href=")[^"]*(")/i, `$1${canonicalUrl}$2`);
    } else {
        html = html.replace(/(<base\s+href="[^"]*"\s*\/?>)/i, `$1\n    <link rel="canonical" href="${canonicalUrl}">`);
    }

    // Markdown alternate — tells LLMs / crawlers a clean .md version exists.
    const mdUrl = `${canonicalUrl === SITE + '/' ? SITE : canonicalUrl}.md`;
    if (/<link\s+rel=["']alternate["']\s+type=["']text\/markdown["']/i.test(html)) {
        html = html.replace(/(<link\s+rel=["']alternate["']\s+type=["']text\/markdown["']\s+href=")[^"]*(")/i, `$1${mdUrl}$2`);
    } else {
        html = html.replace(/(<link\s+rel=["']canonical["']\s+href="[^"]*"\s*\/?>)/i, `$1\n    <link rel="alternate" type="text/markdown" href="${mdUrl}">`);
    }

    // JSON-LD structured data — strip any previous lumeo-seo block, then inject fresh.
    const jsonLd = JSON.stringify(structuredDataFor(route, title, description || ''));
    html = html.replace(/\s*<script\s+type="application\/ld\+json"\s+data-lumeo-seo[^>]*>[\s\S]*?<\/script>/gi, '');
    html = html.replace(/(<\/head>)/i, `    <script type="application/ld+json" data-lumeo-seo>${jsonLd}</script>\n$1`);

    return html;
}

// ---- HTML → Markdown extraction for .md variants + llms-full.txt ----
const turndown = new TurndownService({
    headingStyle: 'atx',
    bulletListMarker: '-',
    codeBlockStyle: 'fenced',
    emDelimiter: '_',
});
// Strip Lumeo-specific noise from the DOM before turndown converts it.
turndown.remove(['script', 'style', 'noscript', 'iframe', 'svg']);

function extractMarkdown(html, title, route) {
    let main;
    try {
        const dom = new JSDOM(html);
        main = dom.window.document.querySelector('main');
    } catch {
        return null;
    }
    if (!main) return null;
    const body = turndown.turndown(main.innerHTML);
    const siteUrl = `${SITE}${route}`;
    return `# ${title}\n\nSource: ${siteUrl}\n\n${body}\n`;
}

const satoriOpts = {
    width: 1280,
    height: 640,
    fonts: [
        { name: 'Inter', data: interRegular, weight: 400, style: 'normal' },
        { name: 'Inter', data: interBold,    weight: 700, style: 'normal' },
    ],
};

const startAll = Date.now();
let ok = 0, fail = 0;
const mdChunks = []; // collected for llms-full.txt

for (const route of routes) {
    try {
        const htmlPath = route === '/'
            ? join(wwwroot, 'index.html')
            : join(wwwroot, route, 'index.html');
        if (!existsSync(htmlPath)) {
            fail++;
            console.error(`✗ ${route} — no prerendered HTML`);
            continue;
        }

        const routeHtml = readFileSync(htmlPath, 'utf8');
        const title = extractTitle(routeHtml) || 'Lumeo';
        const cat = categoryFor(route);
        // Prefer the per-page PageHeader Description; fall back to the category
        // tagline so every route still gets *some* meaningful description.
        const description = descriptions[route] || cat.tagline;

        const svg = await satori(cardTree({ title, subtitle: cat.tagline, category: cat.label }), satoriOpts);
        const png = new Resvg(svg, { background: '#0a0a0a' }).render().asPng();

        const slug = slugFor(route);
        writeFileSync(join(ogDir, `${slug}.png`), png);

        // Rewrite meta tags, title, canonical, JSON-LD.
        const newHtml = rewriteMeta(routeHtml, route, slug, title, description);
        writeFileSync(htmlPath, newHtml, 'utf8');

        // Extract clean Markdown — save a .md sibling for LLM-friendly fetches.
        // /components/button → wwwroot/components/button.md (parallel to /index.html)
        // / → wwwroot/index.md
        const md = extractMarkdown(newHtml, title, route);
        if (md) {
            const mdPath = route === '/'
                ? join(wwwroot, 'index.md')
                : join(wwwroot, route.replace(/^\/+|\/+$/g, '') + '.md');
            mkdirSync(dirname(mdPath), { recursive: true });
            writeFileSync(mdPath, md, 'utf8');
            mdChunks.push({ route, title, description, md });
        }

        ok++;
        if (ok % 40 === 0) console.log(`[og-cards] ${ok}/${routes.length}`);
    } catch (err) {
        fail++;
        console.error(`✗ ${route} — ${err.message}`);
    }
}

const secs = ((Date.now() - startAll) / 1000).toFixed(1);
console.log(`[og-cards] done: ${ok} ok, ${fail} failed, ${secs}s`);

// ---- llms.txt — emerging convention so ChatGPT / Perplexity / Claude can
//      locate canonical Lumeo documentation without scraping the full site. ----
const llmsLines = [
    '# Lumeo',
    '',
    '> A modern, accessible Blazor component library — 164 production-ready components on Tailwind CSS v4, with AI primitives, motion, DataGrid, charts, and RTL/i18n support. MIT-licensed, .NET 10, 889 KB total package.',
    '',
    '## Key pages',
    '',
    `- [Introduction](${SITE}/docs/introduction): What Lumeo is and how it compares to MudBlazor/Radzen/AntBlazor`,
    `- [Getting Started](${SITE}/docs/templates): \`dotnet new\` templates and setup`,
    `- [CLI](${SITE}/docs/cli): \`lumeo add\` / \`lumeo init\` commands`,
    `- [Registry](${SITE}/docs/registry): Component registry for tooling`,
    `- [MCP server](${SITE}/docs/mcp): Model Context Protocol integration for AI agents`,
    `- [Accessibility](${SITE}/docs/accessibility): WCAG AA compliance notes`,
    `- [Theming](${SITE}/themes): Live theme customizer`,
    `- [Changelog](${SITE}/docs/changelog)`,
    '',
    '## Components',
    '',
];
for (const r of routes.filter(x => x.startsWith('/components/')).sort()) {
    const name = r.replace('/components/', '').split('-').map(s => s[0].toUpperCase() + s.slice(1)).join(' ');
    const desc = descriptions[r] || 'Blazor component';
    llmsLines.push(`- [${name}](${SITE}${r}): ${desc}`);
}
llmsLines.push('', '## Blocks (copy-paste UI)', '');
for (const r of routes.filter(x => x.startsWith('/blocks/')).sort()) {
    const name = r.replace('/blocks/', '').split('-').map(s => s[0].toUpperCase() + s.slice(1)).join(' ');
    const desc = descriptions[r] || 'Pre-built UI block';
    llmsLines.push(`- [${name}](${SITE}${r}): ${desc}`);
}
writeFileSync(join(wwwroot, 'llms.txt'), llmsLines.join('\n'), 'utf8');
console.log(`[og-cards] wrote llms.txt (${llmsLines.length} lines)`);

// ---- llms-full.txt — Anthropic/Vercel/Cloudflare style full-content dump.
//      One fetch gives an LLM every public doc page in clean Markdown. ----
const llmsFullLines = [
    '# Lumeo — full documentation',
    '',
    '> This file concatenates every public page of the Lumeo docs site as Markdown so that AI tools (ChatGPT, Claude, Perplexity, Cursor, etc.) can cite us with authority from a single fetch.',
    '',
    '> Canonical home: ' + SITE,
    '',
    '> License: MIT · Bundle: 889 KB · Stack: Blazor WASM/Server, .NET 10, Tailwind CSS v4',
    '',
    '---',
    '',
];
// Order the chunks meaningfully: root first, then docs, components, blocks, others.
function order(r) {
    if (r === '/') return 0;
    if (r.startsWith('/docs/')) return 1;
    if (r.startsWith('/components/')) return 2;
    if (r.startsWith('/blocks/')) return 3;
    return 4;
}
mdChunks.sort((a, b) => {
    const da = order(a.route), db = order(b.route);
    if (da !== db) return da - db;
    return a.route.localeCompare(b.route);
});
for (const chunk of mdChunks) {
    llmsFullLines.push(chunk.md.trim(), '', '---', '');
}
writeFileSync(join(wwwroot, 'llms-full.txt'), llmsFullLines.join('\n'), 'utf8');
console.log(`[og-cards] wrote llms-full.txt (${mdChunks.length} pages, ${(llmsFullLines.join('\n').length / 1024).toFixed(1)} kB)`);

// Fail the step only if a large fraction fails (cards fall back to the
// site-wide /social-preview.png for routes whose PNG is missing).
if (fail > 0 && fail / (ok + fail) > 0.15) {
    process.exitCode = 1;
}
