export type Rgb = [number, number, number];
export interface Palette { ambient: Rgb; accent: Rgb }

export const DEFAULT_PALETTE: Palette = { ambient: [217, 145, 79], accent: [233, 164, 73] };

function toHsl([red, green, blue]: Rgb): [number, number, number] {
  const r = red / 255, g = green / 255, b = blue / 255;
  const max = Math.max(r, g, b), min = Math.min(r, g, b), delta = max - min;
  const lightness = (max + min) / 2;
  if (delta === 0) return [0, 0, lightness];
  const saturation = delta / (1 - Math.abs(2 * lightness - 1));
  const hue = max === r ? ((g - b) / delta) % 6 : max === g ? (b - r) / delta + 2 : (r - g) / delta + 4;
  return [(hue * 60 + 360) % 360, saturation, lightness];
}

function fromHsl(hue: number, saturation: number, lightness: number): Rgb {
  const amplitude = saturation * Math.min(lightness, 1 - lightness);
  const channel = (offset: number): number => {
    const k = (offset + hue / 30) % 12;
    return Math.round(255 * (lightness - amplitude * Math.max(-1, Math.min(k - 3, 9 - k, 1))));
  };
  return [channel(0), channel(8), channel(4)];
}

/**
 * Picks the most characteristic colour of a cover. Averaging turns nearly every cover brown,
 * so pixels vote for a hue, weighted by how colourful they are.
 */
export function extractPalette(pixels: ArrayLike<number>): Palette {
  const bins = Array.from({ length: 24 }, () => ({ weight: 0, r: 0, g: 0, b: 0 }));
  let grey = 0, count = 0;
  for (let index = 0; index + 3 < pixels.length; index += 4) {
    if (pixels[index + 3]! < 128) continue;
    const color: Rgb = [pixels[index]!, pixels[index + 1]!, pixels[index + 2]!];
    const [hue, saturation, lightness] = toHsl(color);
    count++; grey += lightness;
    const weight = saturation ** 2 * (1 - Math.abs(2 * lightness - 1)) ** .5;
    if (weight < .02) continue;
    const bin = bins[Math.floor(hue / 15) % 24]!;
    bin.weight += weight; bin.r += color[0] * weight; bin.g += color[1] * weight; bin.b += color[2] * weight;
  }
  if (count === 0) return DEFAULT_PALETTE;
  const best = bins.reduce((a, b) => (b.weight > a.weight ? b : a));
  // A black-and-white cover gets neutral light instead of an invented hue.
  if (best.weight / count < .01) {
    const tone = Math.round(150 + 70 * (grey / count));
    return { ambient: [tone, tone, tone], accent: [226, 222, 214] };
  }
  const [hue, saturation, lightness] = toHsl([best.r / best.weight, best.g / best.weight, best.b / best.weight]);
  return {
    ambient: fromHsl(hue, Math.max(.45, saturation), Math.min(.62, Math.max(.42, lightness))),
    // The accent is drawn on dark surfaces, so it is kept bright enough to read.
    accent: fromHsl(hue, Math.min(.85, Math.max(.5, saturation)), .68)
  };
}
