import React from "react";
import {
  AbsoluteFill,
  Img,
  staticFile,
  useCurrentFrame,
  useVideoConfig,
} from "remotion";
import type { Caption } from "@remotion/captions";
import voice from "./voice.json";

import { Preview } from "./Previews";
export const ink = "#222631",
  peach = "#ffb582",
  orange = "#f86530",
  paper = "#fff9ee";
export const face =
  '"Segoe UI Variable Display", "Segoe UI", "Noto Sans SC", "Microsoft YaHei", sans-serif';
export const bold = '"Segoe UI", "Noto Sans SC","Microsoft YaHei",sans-serif';
export const type = '"Segoe UI Variable Display", "Segoe UI", sans-serif';
export const windowShadow =
  "0 2px 5px #4624120f, 0 15px 31px -10px #6d3a2923, 0 45px 85px -32px #6528134a, 0 100px 165px -60px #91370d25";
export const box = (
  left: number,
  top: number,
  width?: number | string,
  height?: number | string,
): React.CSSProperties => ({ position: "absolute", left, top, width, height });
export const mid: React.CSSProperties = {
  display: "flex",
  alignItems: "center",
  justifyContent: "center",
};
export const scale = (n: number) => "scale(" + n + ")";
export const shift = (x: number, y: number) =>
  "translate(" + x + "px, " + y + "px)";
export const clip = (v: number) => Math.min(1, Math.max(0, v));
export const ramp = (t: number, a: number, b: number) =>
  clip((t - a) / (b - a));
export const ease = (t: number, a: number, b: number) => {
  const p = ramp(t, a, b);
  return p * p * p * (10 + p * (-15 + 6 * p));
};
export const pop = (t: number, start: number, length: number) =>
  1 - Math.pow(1 - ramp(t, start, start + length), 4);
export const lerp = (a: number, b: number, p: number) => a + (b - a) * p;
export const useSec = () => useCurrentFrame() / useVideoConfig().fps;
export const smooth = (t: number, k: Array<[number, number]>) =>
  k
    .slice(1)
    .reduce((v, [e, y], i) => v + (y - k[i][1]) * ease(t, k[i][0], e), k[0][1]);
export function Wallpaper({ dark = false, t }: { dark?: boolean; t: number }) {
  const x = Math.sin(t * 0.53),
    y = Math.cos(t * 0.46);
  return (
    <AbsoluteFill
      style={{ overflow: "hidden", background: dark ? "#20232c" : "#f2ddca" }}
    >
      <div
        style={{
          ...box(-190, -210, 2290, 1500),
          transform: shift(77 * x, 54 * y),
          background: dark
            ? "radial-gradient(80% 59% at 53% 93%,#3e3033, transparent 86%),radial-gradient(60% 70% at 40% 50%, #292e39, #1c2029)"
            : "radial-gradient(57% 65% at 72% 26%,#fffcec 7%,#fff2d9b3 49%,#ffdeb000 98%),radial-gradient(60% 80% at 19% 48%, #fdf8f0 10%,#f5e7dc 43%,#f8cfb900 92%),linear-gradient(157deg,#f8b398 0%,#f7a97f 46%,#f86d37 91%)",
        }}
      />
      {!dark ? (
        <div
          style={{
            ...box(-520, -400, 2990, 1900),
            background:
              "linear-gradient(126deg, transparent 21%, #ffe7e012 28%, #ffffff51 38%, #ffffff00 45%, #fffaf345 55%, transparent 63%, #ff682a18 80%, #f0783b50)",
            transform: shift(x * 85, 0),
          }}
        />
      ) : null}
      <AbsoluteFill
        style={{
          backgroundImage: 'url("' + staticFile("texture.png") + '")',
          backgroundSize: "453px 453px",
          opacity: dark ? 0.028 : 0.05,
          mixBlendMode: dark ? "screen" : "multiply",
        }}
      />
    </AbsoluteFill>
  );
}
export function SymbolMark({
  size,
  t = 0,
  animated = false,
  flat = false,
}: {
  size: number;
  t?: number;
  animated?: boolean;
  flat?: boolean;
}) {
  return (
    <div
      style={{
        width: size,
        height: size,
        borderRadius: size * 0.31,
        ...mid,
        gap: size * 0.059,
        background: flat ? "transparent" : ink,
        boxShadow: flat
          ? "none"
          : "inset 0 2px 2px #ffffff22, 0 15px 35px -18px #13090266",
      }}
    >
      {[0.245, 0.59, 0.438, 0.21].map((h, i) => {
        const drift = animated
          ? (0.12 * Math.sin(t * 12 + i * 1.65) + 0.12) *
            Math.max(0, 1 - t / 1.24)
          : 0;
        return (
          <div
            key={i}
            style={{
              width: size * 0.112,
              height: size * (h + drift),
              borderRadius: 100,
              background: i < 2 ? peach : paper,
            }}
          />
        );
      })}
    </div>
  );
}

export const waveAt = (frame: number, i: number) =>
  voice.amp[frame + Math.round(5 * Math.sin(i * 8.56))] ?? 0;
export function SoundWave({
  frame,
  fill,
  n = 9,
  w = 5,
  h = 48,
}: {
  frame: number;
  fill: string;
  n?: number;
  w?: number;
  h?: number;
}) {
  return (
    <span style={{ ...mid, flexDirection: "row", gap: w * 0.8, height: h }}>
      {Array.from({ length: n }, (_, i) => (
        <span
          key={i}
          style={{
            width: w,
            borderRadius: w,
            backgroundColor: fill,
            height:
              w +
              (h - w) *
                waveAt(frame, i) *
                (0.38 +
                  0.62 * Math.abs(Math.sin(i * 2.83 + 1.3 + frame * 0.28))) *
                (0.35 + 0.65 * Math.sin(((i + 0.5) * Math.PI) / n)),
          }}
        />
      ))}
    </span>
  );
}
const lines: (Caption & { who: string })[] = voice.cues;
export const Dialogue: React.FC = () => {
  const frame = useCurrentFrame();
  const at = (frame * 1000) / 30;
  const cue = lines.find((c) => at >= c.startMs && at < c.endMs);
  if (!cue || (at >= 13500 && at < 16290)) return null;
  const narrator=cue.who==="Voice";
  const isA = cue.who === "Duet",
    accent = isA ? peach : "#fffdf8";
  const k = pop(at, cue.startMs, 133);
  return (
    <AbsoluteFill
      style={{ ...mid, top: narrator?778:885, height: 119, overflow: "visible" }}
    >
      <div
        style={{
          ...mid,
          padding: "18px 40px 21px 34px",
          gap: 21,
          boxShadow: "0 14px 35px -12px #41140450",
          background: "#22252ff7",
          borderRadius: 69,
          color: "#fffdfa",
          lineHeight: 1.36,
          transform: shift(0, 9 * (1 - k)),
          opacity: 0.75 + 0.25 * k,
        }}
      >
        <SoundWave frame={frame} fill={narrator?peach:accent} n={7} h={47} w={5} />
        <div
          style={{
            display:narrator?"none":"block",
            fontFamily: isA ? bold : type,
            fontSize: isA ? 36 : 34,
            color: accent,
            fontWeight: 660,
          }}
        >
          {cue.who}
        </div>
        <div
          style={{
            display:narrator?"none":"block",
            backgroundColor: "#ffffff4d",
            width: 1.6,
            height: 37,
            margin: "0 7px",
          }}
        />
        <div
          style={{
            fontFamily: type,
            fontSize: 42,
            fontWeight: 570,
            letterSpacing: 0.25,
          }}
        >
          {cue.text}
        </div>
      </div>
    </AbsoluteFill>
  );
};
export const Picture: React.FC<{
  name: string;
  w: number;
  h?: number;
  style?: React.CSSProperties;
}> = ({ name, w, h, style }) => name!=="panel"?<Preview name={name}/>: (
  <Img
    src={staticFile(name + ".png")}
    style={{ ...box(0, 0, w, h), ...style }}
  />
);
export function Wordmark({ size, t = 2 }: { size: number; t?: number }) {
  return (
    <div style={{ ...mid, gap: size * 0.21, flexDirection: "row" }}>
      <SymbolMark size={size} t={t} animated />
      <span
        style={{
          fontFamily: bold,
          fontWeight: 750,
          letterSpacing: -size * 0.067,
          fontSize: size * 0.998,
          lineHeight: 1.15,
          marginTop: -size * 0.075,
        }}
      >
        Duet
      </span>
    </div>
  );
}
export function Cursor({
  x,
  y,
  agent = false,
  size = 56,
  press = -1,
  tag = "",
  angle = 0,
  light = false,
  glow = 1,
}: {
  x: number;
  y: number;
  agent?: boolean;
  size?: number;
  press?: number;
  tag?: string;
  angle?: number;
  light?: boolean;
  glow?: number;
}) {
  const q = press < 0 ? 0 : ramp(press, 0, 0.39);
  const u = 1 - 0.15 * Math.sin(Math.PI * ramp(press, 0, 0.21));
  const color = agent ? orange : light ? paper : ink;
  return (
    <div
      style={{
        ...box(x, y, 0, 0),
        zIndex: 22,
        transform: scale((size / 60) * u),
        transformOrigin: "0 0",
      }}
    >
      {agent && (
        <div
          style={{
            ...box(-38, -38, 76, 76),
            borderRadius: 100,
            background: "#ff683339",
            opacity: glow,
            ...mid,
          }}
        >
          <div
            style={{
              width: 32,
              height: 32,
              background: orange,
              borderRadius: 99,
            }}
          />
        </div>
      )}
      {q > 0 && q < 1 ? (
        <div
          style={{
            ...box(-34, -34, 68, 68),
            borderRadius: 99,
            border: "3px solid " + color,
            opacity: 1 - q,
            transform: scale(1 + q * 1.65),
          }}
        />
      ) : null}
      <svg
        width="80"
        height="85"
        viewBox="-9 -9 80 85"
        style={{
          ...box(-9, -9),
          filter: "drop-shadow(0 4px 5px #2717012d)",
          transform: "rotate(" + angle + "deg)",
          transformOrigin: "9px 9px",
        }}
      >
        <path
          d="M0 0 L17 58 L28 38 L46 56 L56 46 L38 28 L57 18 Z"
          fill={light ? paper : ink}
          stroke={light ? ink : "#fff"}
          strokeWidth="4.4"
          strokeLinejoin="round"
        />
      </svg>
      {tag && (
        <div
          style={{
            ...box(43, 65),
            color: agent ? ink : "white",
            fontWeight: 700,
            fontSize: 28,
            padding: "5px 21px 7px",
            borderRadius: "6px 22px 22px 22px",
            boxShadow: "0 5px 9px #38231517",
            background: agent ? "#ffb582" : ink,
            whiteSpace: "nowrap",
          }}
        >
          {tag}
        </div>
      )}
    </div>
  );
}
