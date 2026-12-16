import React from "react";
import { AbsoluteFill } from "remotion";
import {
  box,
  Cursor,
  ease,
  ink,
  lerp,
  mid,
  orange,
  Picture,
  pop,
  ramp,
  scale,
  shift,
  smooth,
  SymbolMark,
  type,
  useSec,
  windowShadow,
} from "./Design";
import { Outline } from "./Desk";

function Figure({ t, change }: { t: number; change: boolean }) {
  const m = change ? t - 21.53 : t - 18.58;
  const amount = change ? "+12.5%" : "¥1.8M";
  const label = change ? "Growth from April" : "May revenue";
  return (
    <div
      style={{
        ...box(1112, 277, 718, 395),
        color: ink,
        fontFamily: type,
        opacity: pop(m, -0.24, 0.53) * (change ? 1 : 1 - ease(t, 21.09, 21.38)),
        transform: shift(0, -95 * (!change ? ease(t, 21.09, 21.38) : 0)),
      }}
    >
      <div
        style={{
          fontSize: 57,
          fontWeight: 565,
          marginLeft: 14,
          letterSpacing: 1,
        }}
      >
        {label}
      </div>
      <div
        style={{
          display: "flex",
          alignItems: "baseline",
          letterSpacing: -12,
          fontFamily: "Segoe UI",
          fontWeight: 670,
          fontSize: change ? 205 : 216,
          overflow: "hidden",
          marginTop: 2,
          lineHeight: 1.18,
        }}
      >
        {Array.from(amount).map((c, i) => (
          <span
            key={i}
            style={{
              display: "inline-block",
              color: change && i === 0 ? "#df5225" : ink,
              transform: shift(0, (1 - pop(m, 0.048 * i, 0.53)) * 285),
            }}
          >
            {c}
          </span>
        ))}
        {!change && (
          <span
            style={{
              fontFamily: type,
              letterSpacing: 1,
              fontSize: 54,
              fontWeight: 575,
              marginLeft: 31,
              opacity: pop(m, 0.16, 0.31),
            }}
          >

          </span>
        )}
      </div>
      <svg style={box(-8, change ? 322 : 341)} width="724" height="79">
        <path
          d={change ? "M26 44 Q348 3 692 32" : "M29 37 Q312 8 617 26"}
          fill="none"
          stroke={orange}
          strokeWidth="11"
          pathLength="1"
          strokeDasharray="1 1"
          strokeDashoffset={1 - pop(m, 0.33, 0.65)}
          strokeLinecap="round"
        />
      </svg>
    </div>
  );
}

export const May: React.FC = () => {
  const t = useSec() + 15.7333333;
  const open = ease(t, 15.74, 16.43),
    together = ease(t, 17.54, 18.49);
  const out = ease(t, 22.34, 23.07);
  const focus = 1.98 - 0.21 * open - 0.33 * together;
  const width = 593 * focus,
    height = 430 * focus;
  const posX = lerp(960 - width * 0.5, 132, together);
  const posY = lerp(459 - height * 0.5, 470 - height * 0.5, together);
  const hY = smooth(t, [
    [16, 236],
    [16.82, 236],
    [17.17, 174],
    [17.6, 174],
    [18.36, 235],
    [20.21, 235],
    [20.68, 174],
    [21.06, 235],
    [21.59, 356],
  ]);
  const hX = smooth(t, [
    [16, 371],
    [16.6, 341],
    [17.28, 368],
    [18.36, 365],
    [19.43, 379],
    [20.66, 358],
    [21.36, 352],
    [21.62, 373],
    [22.45, 434],
  ]);
  const result = t >= 21.57;
  const reveal =
    ease(t, 17.25, 17.65) -
    ease(t, 18.06, 18.46) +
    ease(t, 20.24, 20.58) -
    ease(t, 21.3, 21.62);
  const graph = pop(t, 17.8, 0.47);
  return (
    <AbsoluteFill style={{ opacity: 1 - out, transform: shift(-380 * out, 0) }}>
      <div
        style={{
          ...box(posX, posY, width, height),
          borderRadius: 35,
          overflow: "hidden",
          boxShadow: windowShadow,
          background: "#fff",
        }}
      >
        <div
          style={{
            ...box(0, 0, 593, 430),
            transformOrigin: "0 0",
            transform: scale(focus),
          }}
        >
          <Picture name={result ? "growth" : "sum"} w={1120} />
          <div style={{ ...box(590, 0, 20, 430), background: "#fff" }} />
          <Outline x={252} y={174} w={168} h={122} soft opacity={reveal} />
          <Outline x={252} y={hY} w={168} h={61} opacity={1 - reveal * 0.92} />
          {result && (
            <div
              style={{
                ...box(257, 358, 159, 54),
                background: "#f7904b26",
                borderRadius: 8,
              }}
            />
          )}
          <Cursor
            x={hX}
            y={hY + 33}
            size={42}
            agent
            press={t - (result ? 21.64 : t > 18 ? 18.79 : 16.05)}
          />
        </div>
      </div>
      {graph > 0 && (
        <>
          <Figure t={t} change={false} />
          <Figure t={t} change />
        </>
      )}
    </AbsoluteFill>
  );
};

function Slide({ t }: { t: number }) {
  // The English slide shares the same anchor points as the original edit.
  const age = t - 25.33;
  const z = ease(t, 25.23, 25.87);
  const b = pop(t, 24.16, 0.37) * (1 - ease(t, 26.01, 26.54));
  const originX = 63,
    originY = 339;
  const c = smooth(t, [
    [22.7, 542],
    [23.46, 468],
    [24.73, 389],
    [25.17, 386],
    [25.93, 673],
    [26.75, 768],
    [27.67, 836],
    [29, 865],
  ]);
  const v = smooth(t, [
    [22.7, 521],
    [23.46, 463],
    [24.74, 381],
    [25.12, 389],
    [25.86, 413],
    [26.75, 448],
    [27.67, 442],
    [29, 462],
  ]);
  return (
    <div
      style={{
        ...box(0, 0, 1152, 648),
        background: "#fff8ea",
        overflow: "hidden",
      }}
    >
      <Picture name={age > 0.55 ? "big" : "mid"} w={1152} />
      {t >= 25.215 && t <= 25.93 && (
        <>
          <div style={{ ...box(46, 258, 626, 155), background: "#fff8ea" }} />
          <div
            style={{
              ...box(0, 0, 1152, 648),
              clipPath: "inset(256px 460px 225px 45px)",
              transformOrigin: originX + "px " + originY + "px",
              transform: scale(lerp(72 / 138, 1, z)),
            }}
          >
            <Picture name="big" w={1152} />
          </div>
        </>
      )}
      <Outline
        x={46}
        y={lerp(283, 255, z)}
        w={lerp(348, 630, z)}
        h={lerp(112, 166, z)}
        opacity={b}
      />
      <div
        style={{
          ...box(75, 422),
          ...mid,
          padding: "8px 17px 10px",
          background: ink,
          color: "#fff",
          opacity: b,
          transform: shift(0, 20 * z),
          borderRadius: 12,
          gap: 14,
          fontSize: 26,
          fontWeight: 550,
          boxShadow: "0 7px 15px #41281c22",
        }}
      >
        <span style={{ fontFamily: "Georgia" }}>A</span>
        {Math.round(lerp(72, 138, z))} pt
      </div>
      <div style={{ opacity: (1 - ease(t, 26.26, 26.86)) * pop(t, 22.8, 0.4) }}>
        <Cursor
          x={c}
          y={v}
          agent
          size={lerp(44, 61, z)}
          press={t - (t < 25.3 ? 24.79 : 25.55)}
        />
      </div>
    </div>
  );
}
export const Report: React.FC = () => {
  const t = useSec() + 22.4333333;
  const exit = ease(t, 28.73, 29.53);
  const enter = ease(t, 22.43, 23.14);
  const focus = ease(t, 23.52, 24.61) - ease(t, 24.99, 26.25);
  const frameScale = 1.055 + 0.04 * ramp(t, 22.4, 28.75) + focus * 0.89;
  // Match the preview inside the Duet window exactly during the pull-back.
  const back = 1 - exit;
  const zoom = 1 + back * 0.605;
  const s = exit > 0 ? (zoom * 786) / 1152 : frameScale;
  const x =
    exit > 0
      ? 960 + (43 - 436 * back) * zoom
      : 960 - (576 - 161 * focus) * frameScale;
  const y =
    exit > 0
      ? 486 + (-203 - 22.35 * back) * zoom
      : 479 - (324 + 71 * focus) * frameScale;
  return (
    <AbsoluteFill
      style={{ opacity: pop(t, 22.43, 0.47) * (1 - ease(exit, 0.6, 0.97)) }}
    >
      <div
        style={{
          ...box(x, y, 1152, 648),
          transform: shift(698 * (1 - enter), 12 * (1 - enter)) + scale(s),
          transformOrigin: "0 0",
        }}
      >
        <div
          style={{
            ...box(-1, -64, 1154, 713),
            background: "#fff",
            borderRadius: 24,
            boxShadow: windowShadow,
            overflow: "hidden",
          }}
        >
          <div
            style={{
              ...box(0, 0, 1154, 64),
              display: "flex",
              alignItems: "center",
              gap: 15,
              paddingLeft: 26,
              fontWeight: 580,
              fontSize: 23,
            }}
          >
            <SymbolMark size={38} />
            <span
              style={{ fontWeight: 710, letterSpacing: -0.85, fontSize: 26 }}
            >
              Duet
            </span>
            <div
              style={{
                height: 22,
                width: 1,
                background: "#ccc",
                margin: "0 5px",
              }}
            />
            <span style={{ color: "#c45027" }}>PowerPoint</span>
            <span style={{ color: "#555867", fontWeight: 520, fontSize: 21 }}>
              Monthly review.pptx
            </span>
            <div
              style={{
                marginLeft: "auto",
                marginRight: 24,
                fontSize: 18,
                color: "#656973",
              }}
            >
              1 / 1
            </div>
          </div>
          <div style={box(1, 64, 1152, 648)}>
            <Slide t={t} />
          </div>
        </div>
      </div>
    </AbsoluteFill>
  );
};
