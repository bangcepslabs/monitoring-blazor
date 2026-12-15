import assert from 'node:assert/strict';
import { readFile } from 'node:fs/promises';
import test from 'node:test';

const styles = await readFile(new URL('../../wwwroot/app.css', import.meta.url), 'utf8');
const baseTheme = readBlock(':root');
const lightTheme = readBlock('[data-theme="light"]');

function readBlock(selector) {
  const escapedSelector = selector.replace(/[.*+?^${}()|[\]\\]/g, '\\$&');
  const matches = [...styles.matchAll(new RegExp(`^${escapedSelector}\\s*\\{([^}]*)\\}`, 'gm'))];
  return matches.at(-1)?.[1] ?? '';
}

function variable(theme, name) {
  const match = theme.match(new RegExp(`--${name}:\\s*([^;]+);`))
    ?? baseTheme.match(new RegExp(`--${name}:\\s*([^;]+);`));
  assert.ok(match, `expected --${name} to be defined`);
  return match[1].trim();
}

function parseHex(value) {
  return value.match(/[\da-f]{2}/gi).map(component => Number.parseInt(component, 16));
}

function parseColor(value) {
  if (value.startsWith('#')) {
    return { rgb: parseHex(value), alpha: 1 };
  }

  const match = value.match(/rgba?\(([^)]+)\)/);
  assert.ok(match, `unsupported color value: ${value}`);
  const [red, green, blue, alpha = '1'] = match[1].split(/[\s,\/]+/).filter(Boolean);
  return { rgb: [red, green, blue].map(Number), alpha: Number(alpha) };
}

function composite(foreground, background) {
  return foreground.rgb.map((channel, index) => Math.round(channel * foreground.alpha + background[index] * (1 - foreground.alpha)));
}

function luminance(rgb) {
  const linear = rgb.map(channel => {
    const value = channel / 255;
    return value <= 0.04045 ? value / 12.92 : ((value + 0.055) / 1.055) ** 2.4;
  });
  return linear[0] * 0.2126 + linear[1] * 0.7152 + linear[2] * 0.0722;
}

function contrastRatio(first, second) {
  const firstLuminance = luminance(first);
  const secondLuminance = luminance(second);
  return (Math.max(firstLuminance, secondLuminance) + 0.05) / (Math.min(firstLuminance, secondLuminance) + 0.05);
}

test('status badge colors meet WCAG AA contrast in dark and light themes', () => {
  for (const [themeName, theme] of [['dark', baseTheme], ['light', lightTheme]]) {
    const pageBackground = parseColor(variable(theme, 'bg-page')).rgb;
    const cardBackground = composite(parseColor(variable(theme, 'card-bg')), pageBackground);

    for (const status of ['success', 'warning', 'danger']) {
      const badgeRule = styles.match(new RegExp(`\\.text-bg-${status}\\s*\\{([^}]*)\\}`))?.[1] ?? '';
      assert.match(badgeRule, new RegExp(`background:\\s*var\\(--${status}-subtle\\)`));
      assert.match(badgeRule, new RegExp(`color:\\s*var\\(--${status}\\)`));

      const foreground = parseColor(variable(theme, status)).rgb;
      const subtleBackground = composite(parseColor(variable(theme, `${status}-subtle`)), cardBackground);
      const ratio = contrastRatio(foreground, subtleBackground);

      assert.ok(ratio >= 4.5, `${themeName} ${status} contrast was ${ratio.toFixed(2)}:1`);
    }
  }
});

test('theme tokens stay consolidated and placeholder text remains readable', () => {
  assert.equal([...styles.matchAll(/^:root\s*\{/gm)].length, 1);
  assert.equal([...styles.matchAll(/^\[data-theme="light"\]\s*\{/gm)].length, 1);

  const placeholderRule = styles.match(/\.form-control::placeholder\s*\{([^}]*)\}/)?.[1] ?? '';
  assert.match(placeholderRule, /color:\s*var\(--text-muted\)/);
  assert.match(placeholderRule, /opacity:\s*1\b/);

  for (const [themeName, theme] of [['dark', baseTheme], ['light', lightTheme]]) {
    const pageBackground = parseColor(variable(theme, 'bg-page')).rgb;
    const inputBackground = composite(parseColor(variable(theme, 'input-bg')), pageBackground);
    const placeholder = parseColor(variable(theme, 'text-muted')).rgb;
    const ratio = contrastRatio(placeholder, inputBackground);
    assert.ok(ratio >= 4.5, `${themeName} placeholder contrast was ${ratio.toFixed(2)}:1`);
  }
});

test('primary, secondary, muted, and accent text meet WCAG AA on theme surfaces', () => {
  for (const [themeName, theme] of [['dark', baseTheme], ['light', lightTheme]]) {
    const pageBackground = parseColor(variable(theme, 'bg-page')).rgb;
    const cardBackground = composite(parseColor(variable(theme, 'card-bg')), pageBackground);
    const inputBackground = composite(parseColor(variable(theme, 'input-bg')), cardBackground);
    const tableHeaderBackground = composite(parseColor(variable(theme, 'table-header-bg')), cardBackground);
    const surfaces = [
      ['page', pageBackground],
      ['surface', parseColor(variable(theme, 'bg-surface')).rgb],
      ['elevated', parseColor(variable(theme, 'bg-elevated')).rgb],
      ['overlay', parseColor(variable(theme, 'bg-overlay')).rgb],
      ['card', cardBackground]
    ];

    for (const token of ['text-primary', 'text-secondary']) {
      const foreground = parseColor(variable(theme, token)).rgb;
      for (const [surfaceName, background] of surfaces) {
        const ratio = contrastRatio(foreground, background);
        assert.ok(ratio >= 4.5, `${themeName} ${token} on ${surfaceName} contrast was ${ratio.toFixed(2)}:1`);
      }
    }

    const muted = parseColor(variable(theme, 'text-muted')).rgb;
    for (const [surfaceName, background] of [
      ['page', pageBackground],
      ['card', cardBackground],
      ['input', inputBackground],
      ['table header', tableHeaderBackground]
    ]) {
      const ratio = contrastRatio(muted, background);
      assert.ok(ratio >= 4.5, `${themeName} muted text on ${surfaceName} contrast was ${ratio.toFixed(2)}:1`);
    }

    const accent = parseColor(variable(theme, 'accent')).rgb;
    for (const [surfaceName, background] of [['page', pageBackground], ['card', cardBackground]]) {
      const ratio = contrastRatio(accent, background);
      assert.ok(ratio >= 4.5, `${themeName} accent text on ${surfaceName} contrast was ${ratio.toFixed(2)}:1`);
    }
  }
});
