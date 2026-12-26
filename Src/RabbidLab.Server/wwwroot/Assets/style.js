// The style engine. Every look is defined here once: Solid, Smoked glass, Frosted glass, Black glass, Tinted glass and Dark, all flat. Each part (dialogs, side panel, menus, toasts, sign-in card) uses one, set on <html> as --sty-<part>-bg, -blur, -edge and data-sty-<part>. Loaded first on every page.
(() => {
  const LOOKS = {
    solid: null,
    glass: (a) => ({ bg: `color-mix(in srgb, var(--panel) ${a}%, transparent)`, blur: 'blur(16px) saturate(135%)', edge: 'color-mix(in srgb, var(--text) 10%, transparent)' }),
    frost: (a) => ({ bg: `color-mix(in srgb, color-mix(in srgb, var(--panel), #fff 12%) ${a}%, transparent)`, blur: 'blur(28px) saturate(180%)', edge: 'color-mix(in srgb, var(--text) 16%, transparent)' }),
    black: (a) => ({ bg: `color-mix(in srgb, var(--sty-black, #000) ${a}%, transparent)`, blur: 'blur(22px) saturate(148%)', edge: 'color-mix(in srgb, var(--text) 5%, transparent)' }),
    // The colour of the theme, a strong blur and an edge in the accent: what windows are made of (picked 2026-12-17 in the mock, Windows: what they are made of, take C).
    tint: (a) => ({ bg: `color-mix(in srgb, var(--panel) ${a}%, transparent)`, blur: 'blur(28px) saturate(160%)', edge: 'color-mix(in srgb, var(--accent-soft) 18%, transparent)' }),
    dark: () => ({ bg: 'color-mix(in srgb, var(--night) 88%, transparent)', blur: 'blur(10px) saturate(115%)', edge: 'color-mix(in srgb, var(--text) 8%, transparent)' }),
  };
  // Applies a look to a part: part name (win, panel, menus, toasts, signin), the look, and glass opacity (20 to 95).
  const set = (part, look, glass = 65) => {
    const d = document.documentElement;
    const key = `sty${part[0].toUpperCase()}${part.slice(1)}`;
    const make = LOOKS[look];
    if (!make) {
      delete d.dataset[key];
      ['bg', 'blur', 'edge'].forEach((k) => d.style.removeProperty(`--sty-${part}-${k}`));
      return;
    }
    d.dataset[key] = look;
    Object.entries(make(Math.min(95, Math.max(20, Number(glass) || 65)))).forEach(([k, v]) => d.style.setProperty(`--sty-${part}-${k}`, v));
  };
  window.RabbidLabStyle = { LOOKS: Object.keys(LOOKS), set, seeThrough: (look) => ['glass', 'frost', 'black', 'tint'].includes(look) };
})();
