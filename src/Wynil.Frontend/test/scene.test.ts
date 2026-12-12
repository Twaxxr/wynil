import assert from 'node:assert/strict';
import { test } from 'node:test';
import { PlaybackClock, formatTime } from '../src/clock.ts';
import { untilNextMinute } from '../src/desk-clock.ts';
import { extractPalette, type Rgb } from '../src/palette.ts';
import { cssName } from '../src/protocol.ts';
import { angleForProgress, angleForRadius, needlePosition, LEAD_IN_RADIUS, RECORD_CENTER, REST_ANGLE, RUN_OUT_RADIUS } from '../src/tonearm.ts';

const radiusAt = (angle: number) => { const p = needlePosition(angle); return Math.hypot(p.x - RECORD_CENTER.x, p.y - RECORD_CENTER.y); };
const image = (...colors: Rgb[]) => colors.flatMap((color) => [...color, 255]);

test('pausing keeps the elapsed time', () => {
  const clock = new PlaybackClock();
  clock.setTimeline(10, 200, 0);
  clock.setPlaying(true, 0);
  assert.equal(clock.seconds(5000), 15);
  clock.setPlaying(false, 5000);
  assert.equal(clock.seconds(60_000), 15);
});

test('position never runs past the end', () => {
  const clock = new PlaybackClock();
  clock.setPlaying(true, 0);
  clock.setTimeline(199, 200, 0);
  assert.equal(clock.seconds(30_000), 200);
  assert.equal(clock.progress(30_000), 1);
});

test('streams without a duration report no progress', () => {
  const clock = new PlaybackClock();
  clock.setPlaying(true, 0);
  clock.setTimeline(0, 0, 0);
  assert.equal(clock.progress(5000), 0);
  assert.equal(clock.seconds(5000), 5);
});

test('times are formatted with hours only when needed', () => {
  assert.equal(formatTime(61), '1:01');
  assert.equal(formatTime(3725), '1:02:05');
});

test('the needle starts in the lead-in and ends at the run-out', () => {
  assert.ok(Math.abs(radiusAt(angleForProgress(0)) - LEAD_IN_RADIUS) < .01);
  assert.ok(Math.abs(radiusAt(angleForProgress(1)) - RUN_OUT_RADIUS) < .01);
});

test('the resting arm is clear of the platter and inside the deck', () => {
  assert.ok(radiusAt(REST_ANGLE) > 460);
  const needle = needlePosition(REST_ANGLE);
  assert.ok(needle.x < 1160 && needle.y < 1000);
  assert.ok(REST_ANGLE < angleForRadius(LEAD_IN_RADIUS));
});

test('a small vivid area wins over a large grey one', () => {
  const { ambient } = extractPalette(image([120, 118, 115], [118, 118, 118], [122, 120, 119], [220, 30, 40]));
  assert.ok(ambient[0] > ambient[1] * 2 && ambient[0] > ambient[2] * 2);
});

test('a monochrome cover stays neutral', () => {
  const { ambient } = extractPalette(image([0, 0, 0], [255, 255, 255], [128, 128, 128]));
  assert.equal(ambient[0], ambient[1]);
  assert.equal(ambient[1], ambient[2]);
});

test('setting names map to style sheet names', () => {
  assert.equal(cssName('WarmWalnut'), 'warm-walnut');
  assert.equal(cssName('CustomImage'), 'custom-image');
});

test('the desk clock wakes right after the minute changes', () => {
  assert.equal(untilNextMinute(new Date(2026, 0, 1, 12, 0, 59, 900)), 120);
  assert.equal(untilNextMinute(new Date(2026, 0, 1, 12, 0, 0, 0)), 60_020);
});
