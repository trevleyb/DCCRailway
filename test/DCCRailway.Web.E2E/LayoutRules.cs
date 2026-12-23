using Microsoft.Playwright;

namespace DCCRailway.Web.E2E;

/// <summary>
/// The refresh's layout rules, measured in the browser (2026-12-23 design, "Rules"): things line up, one-line parts never wrap,
/// nothing sticks out. Each later part runs it on the pages it builds. Returns the rules broken, as sentences; empty when all hold.
/// Rules 3–5 look only at the refresh's own parts (strips, page titles, lists, button rows), so a page not yet rebuilt passes them.
/// </summary>
public static class LayoutRules {
    private const string Script = """
        () => {
          const broken = [];
          const box = el => el.getBoundingClientRect();
          const name = el => el.tagName.toLowerCase() + (el.id ? '#' + el.id : '') + (el.className && typeof el.className === 'string' ? '.' + el.className.trim().split(/\s+/).join('.') : '');
          const shown = el => { const r = box(el); const s = getComputedStyle(el); return r.width > 0 && r.height > 0 && s.visibility !== 'hidden' && s.display !== 'none'; };
          const main = document.querySelector('.dcc-frame > main');
          const search = document.querySelector('.dcc-findrow');
          const side = document.querySelector('.dcc-side');
          // 1. The search box lines up with the first box below it.
          if (main && search && shown(search)) {
            const below = [...main.children].find(el => el !== search && !el.contains(search) && shown(el) && box(el).top >= box(search).bottom - 1);
            if (below && Math.abs(box(below).left - box(search).left) > 1)
              broken.push(`The search box starts at ${box(search).left.toFixed(1)} px but ${name(below)} below it at ${box(below).left.toFixed(1)} px.`);
          }
          // 2. The sidebar's first item is level with the search box.
          if (side && shown(side) && search && shown(search)) {
            const first = side.querySelector('a');
            if (first && Math.abs(box(first).top - box(search).top) > 1)
              broken.push(`The sidebar's first item is at ${box(first).top.toFixed(1)} px but the search box at ${box(search).top.toFixed(1)} px.`);
          }
          // 3. One-line parts stay one line and inside their parent.
          for (const el of document.querySelectorAll('.dcc-strip, .dcc-ptitle, .dcc-list thead tr, .dcc-buttonrow')) {
            if (!shown(el)) continue;
            const kids = [...el.querySelectorAll(':scope > *')].filter(shown);
            const tops = new Set(kids.map(k => Math.round(box(k).top + box(k).height / 2)));
            if (tops.size > 1 && kids.some(k => Math.abs((box(k).top + box(k).height / 2) - (box(kids[0]).top + box(kids[0]).height / 2)) > box(kids[0]).height / 2))
              broken.push(`${name(el)} wraps onto more than one line.`);
            const parent = el.parentElement;
            if (parent && box(el).right > box(parent).right + 1)
              broken.push(`${name(el)} is wider than its parent (${box(el).width.toFixed(0)} px in ${box(parent).width.toFixed(0)} px).`);
          }
          // 4. Nothing in the page sticks out past the main column or its box; what is inside a box that scrolls sideways (a
          //    panel wider than the screen) is cut off by that box, not sticking out.
          const inScroller = el => {
            for (let p = el.parentElement; p && p !== main; p = p.parentElement)
              if (['auto', 'scroll', 'hidden'].includes(getComputedStyle(p).overflowX)) return true;
            return false;
          };
          if (main) {
            const right = box(main).right;
            for (const el of main.querySelectorAll('*')) {
              if (!shown(el) || el.closest('.dcc-menu, [role=dialog], .rz-popup') || inScroller(el)) continue;
              const r = box(el);
              const card = el.parentElement?.closest('.dcc-box, .dcc-item');
              if (r.right > right + 1) { broken.push(`${name(el)} sticks out past the main column by ${(r.right - right).toFixed(0)} px.`); break; }
              if (card && r.right > box(card).right + 1) { broken.push(`${name(el)} sticks out of its box by ${(r.right - box(card).right).toFixed(0)} px.`); break; }
            }
          }
          // 5. Lists of the same kind share column widths.
          const kinds = {};
          for (const t of document.querySelectorAll('table.dcc-list[data-kind]')) {
            if (!shown(t)) continue;
            const widths = [...(t.tHead?.rows[0]?.cells ?? [])].map(c => Math.round(box(c).width));
            const k = t.dataset.kind;
            if (kinds[k] && kinds[k].join() !== widths.join()) broken.push(`Two "${k}" lists have different column widths (${kinds[k].join(', ')} and ${widths.join(', ')}).`);
            kinds[k] ??= widths;
          }
          return broken;
        }
        """;

    /// <summary>The rules this page breaks, as sentences; empty when it keeps them all.</summary>
    public static async Task<IReadOnlyList<string>> CheckAsync(IPage page) => await page.EvaluateAsync<string[]>(Script);
}
