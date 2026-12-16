import { AbsoluteFill } from "remotion";
import {
  box,
  Cursor,
  ease,
  ink,
  mid,
  orange,
  paper,
  peach,
  pop,
  ramp,
  scale,
  shift,
  SoundWave,
  type,
  useSec,
  Wordmark,
} from "./Design";

function flight(p: number, up: boolean) {
  const u = 1 - p;
  const curve = (a: number, b: number, c: number, d: number) =>
    a * u * u * u + 3 * b * u * u * p + 3 * c * u * p * p + d * p * p * p;
  return up
    ? [curve(-430, 660, 1710, 1490), curve(695, 914, 1165, 186)]
    : [curve(2260, 1180, 313, 403), curve(339, 28, 68, 761)];
}
function Ribbon({
  t,
  up,
  outro = false,
}: {
  t: number;
  up: boolean;
  outro?: boolean;
}) {
  const a = up ? 0 : 0.115;
  const progress = outro
    ? 1 - ease(t, 0.05 + a, 1.37 + a)
    : pop(t, -0.04 + a, 0.9);
  const begin = outro
    ? Math.max(0, progress - 0.54)
    : ease(t, 0.04 + a, 1.31 + a);
  const [x, y] = flight(progress, up);
  const pts = Array.from({ length: 76 }, (_, i) =>
    flight(begin + ((progress - begin) * i) / 75, up),
  );
  return (
    <>
      <svg
        width={1920}
        height={1080}
        style={{ ...box(0, 0), opacity: ramp(progress - begin, 0, 0.085) }}
      >
        <polyline
          points={pts.map((p) => p.join(",")).join(" ")}
          fill="none"
          stroke={up ? orange : ink}
          strokeWidth="5"
          strokeLinecap="round"
          strokeDasharray={up ? "2 16" : undefined}
          opacity={up ? 0.81 : 0.67}
        />
      </svg>
      <Cursor
        x={x}
        y={y}
        agent={up}
        angle={up ? 4 : 7}
        size={87}
        press={outro ? -1 : t - 0.52 - a * 2}
      />
    </>
  );
}
export const Bookend: React.FC<{ outro?: boolean }> = ({ outro = false }) => {
  const local = useSec();
  const t = outro ? local - 0.32 : local;
  const reveal = outro ? ease(t, -0.315, 0.07) : 1;
  const decay = outro ? 0 : ease(t, 1.51, 2.05);
  const greeting = outro ? pop(t, 0.19, 0.69) : pop(t, 0.35, 0.53);
  const logo = pop(t, -0.095, 0.61);
  return (
    <AbsoluteFill
      style={{
        opacity: reveal * (1 - decay),
        transform: shift(0, -decay * 158),
      }}
    >
      <div
        style={{
          ...box(0, outro ? 321 : 343, 1920, 286),
          ...mid,
          transform:
            shift(0, (1 - logo) * 35) +
            scale(0.9 + logo * 0.1 + 0.028 * ramp(t, 0.4, 4.5)),
          opacity: 0.59 + 0.41 * logo,
        }}
      >
        <Wordmark size={outro ? 217 : 201} t={t} />
      </div>
      <div
        style={{
          ...box(0, outro ? 647 : 629, 1920),
          ...mid,
          fontFamily: type,
          fontWeight: 555,
          letterSpacing: -1.27,
          fontSize: outro ? 54 : 53,
          opacity: greeting,
          transform: shift(0, (1 - greeting) * 31),
        }}
      >
        {outro ? "Jump in anytime. Your mouse stays yours." : "A desktop assistant you can interrupt."}
      </div>
      <Ribbon t={t} up outro={outro} />
      <Ribbon t={t} up={false} outro={outro} />
      {outro && (
        <div
          style={{
            ...box(0, 966, 1920),
            ...mid,
            color: "#553929",
            fontSize: 25,
            letterSpacing: 0.8,
            fontWeight: 480,
            fontFamily: type,
            opacity: ease(t, 0.83, 1.33) * 0.9,
            whiteSpace: "pre",
          }}
        >
          Duet for Windows   /   Animated intro   ·   Edited desktop capture   ·   Synthetic voices
        </div>
      )}
    </AbsoluteFill>
  );
};

export const Interruption: React.FC = () => {
  const t = useSec();
  const frame = 405 + Math.round(30 * t);
  const second = t >= 1.4;
  const txt = second ? "Just\u00a0May." : "Hold\u00a0on.";
  const k = t - (second ? 1.4 : 0.195);
  const end = ease(t, 2.24, 2.68);
  const fade = second ? 1 : 1 - ease(t, 1.17, 1.4);
  const begin = pop(t, -0.04, 0.32);
  return (
    <AbsoluteFill
      style={{
        background:
          "radial-gradient(ellipse at 55% 109%, #463539, #272b35 53%, #1d2029 110%)",
        ...mid,
        clipPath: "inset(0 0 " + end * 100 + "% 0)",
      }}
    >
      <div
        style={{
          ...box(0, 274, 1920, 147),
          ...mid,
          transform: scale(0.91 + begin * 0.09),
        }}
      >
        <SoundWave frame={frame} n={35} w={8} h={145} fill={peach} />
      </div>
      <div
        style={{
          ...box(0, 418, 1920, 300),
          ...mid,
          opacity: fade,
          fontFamily: type,
          fontWeight: 670,
          fontSize: 185,
          letterSpacing: -8,
          paddingLeft: 8,
        }}
      >
        {Array.from(txt).map((c, i) => {
          const v = pop(k, 0.032 * i, 0.265);
          return (
            <span
              key={i}
              style={{
                color: second && [5, 6, 7].includes(i) ? peach : paper,
                opacity: v,
                transform: shift(0, 62 * (1 - v) - 55 * (1 - fade)),
              }}
            >
              {c}
            </span>
          );
        })}
      </div>
      <svg width={460} height={104} style={box(919, 677)}>
        <path
          d="M32 47 Q230 9 409 29"
          fill="none"
          stroke={orange}
          strokeWidth={13}
          strokeLinecap="round"
          pathLength={1}
          strokeDasharray="1 1"
          strokeDashoffset={1 - pop(t, 1.85, 0.42)}
        />
      </svg>
      <Cursor
        x={
          1196 +
          108 * begin -
          335 * ease(t, 1.08, 1.8) +
          367 * pop(t, 1.85, 0.42)
        }
        y={670 + 58 * begin - 26 * ease(t, 1.46, 1.84) + 17 * Math.sin(t * 2.7)}
        light
        size={76}
        angle={-3}
        press={t - 0.08}
      />
    </AbsoluteFill>
  );
};
