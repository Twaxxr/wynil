import { clamp } from './protocol.ts';

/*
 * Deck geometry in the 1160 × 1000 units of the deck's own aspect ratio. The style sheet places the same
 * parts in percentages, so a change here must be mirrored there.
 */
export const PIVOT = { x: 1024, y: 180 };
export const RECORD_CENTER = { x: 493, y: 492 };
export const ARM_LENGTH = 600;
export const LEAD_IN_RADIUS = 382;
export const RUN_OUT_RADIUS = 152;
export const REST_ANGLE = -84;

const DEGREES = 180 / Math.PI;

/** Rotation in CSS degrees (0 = arm pointing left) that puts the needle on the given groove radius. */
export function angleForRadius(radius: number): number {
  const dx = PIVOT.x - RECORD_CENTER.x;
  const dy = RECORD_CENTER.y - PIVOT.y;
  const distance = Math.hypot(dx, dy);
  const cosine = (ARM_LENGTH ** 2 + distance ** 2 - radius ** 2) / (2 * ARM_LENGTH * distance);
  return -(Math.atan2(dy, dx) + Math.acos(clamp(cosine, -1, 1))) * DEGREES;
}

/** The needle moves at a constant rate across the record, like a real groove. */
export function angleForProgress(progress: number): number {
  return angleForRadius(LEAD_IN_RADIUS + (RUN_OUT_RADIUS - LEAD_IN_RADIUS) * clamp(progress, 0, 1));
}

export function needlePosition(angle: number): { x: number; y: number } {
  const radians = angle / DEGREES;
  return { x: PIVOT.x - ARM_LENGTH * Math.cos(radians), y: PIVOT.y - ARM_LENGTH * Math.sin(radians) };
}
