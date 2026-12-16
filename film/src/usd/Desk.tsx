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
  scale,
  shift,
  smooth,
  type,
  useSec,
  windowShadow,
} from "./Design";

const panel: React.CSSProperties = {
  background: "#fbfaf8",
  borderRadius: 41,
  boxShadow: windowShadow,
  overflow: "hidden",
  border: "1px solid #ffffffa6",
};
const row: React.CSSProperties = {
  display: "flex",
  alignItems: "center",
  flexDirection: "row",
};
function DocIcon({ color, letter }: { color: string; letter: string }) {
  return (
    <div
      style={{
        ...mid,
        background: color,
        width: 39,
        height: 40,
        borderRadius: 7,
        fontSize: 26,
        fontWeight: 760,
        lineHeight: 1,
        color: "white",
        marginRight: 16,
      }}
    >
      {letter}
    </div>
  );
}
function Agenda({ t }: { t: number }) {
  const k1 = [2.38, 2.55, 2.85, 3.12].filter((i) => i <= t).length;
  const k2 = [4.82, 5.04, 5.35, 5.54, 5.9, 6.14].filter((i) => i <= t).length;
  const k3 = [8.51, 8.7, 8.87, 9.15, 10.56, 11.1].filter((i) => i <= t).length;
  const k4 = [29.83, 30.02, 30.31, 30.72].filter((i) => i <= t).length;
  const active = t < 3.72 ? 0 : t < 7.58 ? 1 : t < 29.3 ? 2 : 3;
  const caret = (
    <span
      style={{
        display: "inline-block",
        height: "1.04em",
        width: 3,
        background: "#2e61ad",
        verticalAlign: "-.135em",
        marginLeft: 4,
        opacity: Math.cos(t * 8) > 0.16 || t < 3.55 || t > 29.6 ? 1 : 0.14,
      }}
    />
  );
  const selection = ease(t, 3.18, 3.45) - ease(t, 3.58, 3.8);
  const x = smooth(t, [
    [2.1, 526],
    [2.55, 421],
    [2.99, 382],
    [3.18, 96],
    [3.45, 426],
    [3.72, 441],
    [4.38, 588],
    [5.74, 522],
    [7.37, 552],
    [7.73, 410],
    [8.51, 470],
    [9.48, 545],
    [29, 530],
    [29.49, 281],
    [30.55, 488],
    [31.52, 576],
  ]);
  const y = smooth(t, [
    [2.1, 373],
    [2.84, 216],
    [3.13, 191],
    [3.54, 199],
    [4.38, 362],
    [5.74, 371],
    [7.37, 420],
    [7.73, 433],
    [8.51, 485],
    [9.48, 489],
    [29, 456],
    [29.49, 499],
    [30.8, 524],
    [31.52, 489],
  ]);
  const entries = [
    "May revenue".slice(0, Math.ceil(11*k2/6)),
    "Product launch".slice(0, Math.ceil(14*k3/6)),
    "Next steps".slice(0, Math.ceil(10*k4/4)),
  ];
  return (
    <div
      style={{
        ...box(98, 154, 806, 666),
        ...panel,
        background: "#fff",
        fontFamily: type,
        borderRadius: 32,
      }}
    >
      <div
        style={{
          ...box(0, 0, 804, 93),
          ...row,
          background: "linear-gradient(90deg,#ebf2fd,#f8faff)",
          padding: "0 39px",
          color: "#364460",
          fontSize: 26,
          fontWeight: 550,
        }}
      >
        <DocIcon letter="W" color="#2e61b7" />
        Friday sync.docx
        <svg width={110} height={32} style={{ marginLeft: "auto" }}>
          <g fill="none" stroke="#73819a" strokeWidth={2.4}>
            <path d="M0 15h19 M45 7h16v16H45Z M91 7l17 17 M108 7L91 24" />
          </g>
        </svg>
      </div>
      <div
        style={{
          ...box(87, 161),
          fontWeight: 740,
          fontSize: 65,
          letterSpacing: -1.8,
          lineHeight: 1.33,
        }}
      >
        <span
          style={{ background: "rgba(118,171,248," + selection * 0.4 + ")" }}
        >
          {"Friday sync".slice(0, Math.ceil(11*k1/4))}
        </span>
        {!active && caret}
      </div>
      <div style={{ ...box(90, 284, 621, 2.3), background: "#e2e7ee" }} />
      {entries.map((v, i) => (
        <div
          key={i}
          style={{
            ...box(91, 324 + i * 86, 637, 66),
            ...row,
            fontSize: 43,
            color: "#2c3341",
            fontWeight: 490,
            opacity: pop(t, [3.64, 7.58, 29.23][i], 0.22),
          }}
        >
          <div
            style={{
              width: 76,
              fontFamily: "Segoe UI",
              fontWeight: 560,
              fontSize: 30,
              color: "#5978b0",
              letterSpacing: -1.8,
            }}
          >
            0{i + 1}
          </div>
          <span>
            {v}
            {i + 1 === active && caret}
          </span>
        </div>
      ))}
      <Cursor
        x={x}
        y={y}
        press={t - (t < 4 ? 3.16 : t < 7.3 ? 4.38 : t < 29 ? 7.74 : 29.49)}
        tag={(t >= 3.94 && t < 10) || t >= 29 ? "You" : ""}
        size={t < 3.85 ? 43 : 55}
        angle={5}
      />
    </div>
  );
}

export function PanelTop({
  activeText,
  working = true,
}: {
  activeText: string;
  working?: boolean;
}) {
  return (
    <div style={{ ...box(0, 0, 850, 108), overflow: "hidden" }}>
      <Picture name="panel" w={893} style={{ left: -21, top: -21 }} />
      <div
        style={{
          ...box(225, 17, 270, 85),
          ...row,
          gap: 11,
          background: "#fbfaf8",
          fontSize: 23,
          fontWeight: 460,
          color: "#656973",
        }}
      >
        <div
          style={{
            width: 13,
            height: 13,
            borderRadius: 15,
            background: working ? "#f46b37" : "#40947b",
          }}
        />
        {activeText}
      </div>
    </div>
  );
}
export const TargetRow: React.FC<{ target: string }> = ({ target }) => {
  const files = target === "folder",
    ppt = target === "ppt";
  const caption = files
    ? "Folder · Project files"
    : ppt
      ? "PowerPoint · Monthly review.pptx"
      : "Excel · Income statement.xlsx";
  const col = files ? "#b47317" : ppt ? "#d65328" : "#16825b";
  return (
    <div
      style={{
        ...box(39, 103, 765, 45),
        ...row,
        color: "#454956",
        fontFamily: type,
        fontWeight: 660,
        fontSize: 27,
      }}
    >
      <svg
        width={30}
        height={30}
        viewBox="0 0 30 30"
        style={{ marginRight: 13 }}
        fill="none"
        stroke={col}
        strokeWidth={2.4}
        strokeLinejoin="round"
      >
        <path
          d={
            files
              ? "M2 7V5H12L15 9H27V25H2Z M2 10H27"
              : ppt
                ? "M2 4H28V22H2ZM15 22V27 M8 27H22 M9 16L13 13L17 16L22 10"
                : "M3 4H27V26H3Z M3 12H27 M3 19H27 M11 4V26 M19 4V26"
          }
        />
      </svg>
      <span>{caption}</span>
      <svg width={18} height={16} style={{ marginLeft: 15 }}>
        <path
          d="M1 4L9 12L17 4"
          fill="none"
          stroke="#767b87"
          strokeWidth="1.7"
        />
      </svg>
      <span
        style={{
          marginLeft: "auto",
          fontSize: 23,
          fontWeight: 400,
          color: "#7b808c",
        }}
      >
        Save a copy
      </span>
    </div>
  );
};
export function Outline({
  x,
  y,
  w,
  h,
  soft = false,
  opacity = 1,
}: {
  x: number;
  y: number;
  w: number;
  h: number;
  soft?: boolean;
  opacity?: number;
}) {
  return (
    <div
      style={{
        ...box(x, y, w, h),
        boxSizing: "border-box",
        border: "3px " + (soft ? "solid " : "dashed ") + orange,
        borderRadius: 11,
        background: soft ? "#ff8f4826" : "#ff99500b",
        opacity,
      }}
    />
  );
}

function Directory({ t, report }: { t: number; report: boolean }) {
  const y = report ? 246 : 182;
  const k = report ? ease(t, 12.72, 13.61) : ease(t, 5.7, 7.7);
  return (
    <div style={{ ...box(0, 0, 1120, 630) }}>
      <Picture name="book" w={1120} />
      <Outline
        x={24}
        y={y - 32}
        w={1071}
        h={64}
        opacity={report ? k : pop(t, 6.75, 0.7)}
      />
      <Cursor
        x={report ? 520 - 122 * k : 710 - 301 * k}
        y={
          report
            ? y + 140 * (1 - k)
            : y + 275 * (1 - k) + 21 * Math.sin(k * 5.9)
        }
        size={report ? 50 : 62}
        agent
        tag={t < 6.89 ? "Duet" : ""}
        press={report ? -1 : t - 7.74}
      />
    </div>
  );
}
function Sum({ t }: { t: number }) {
  const k = pop(t, 11.6, 0.38);
  const a = pop(t, 10.26, 0.38) - ease(t, 11.38, 11.68);
  const x = smooth(t, [
    [8, 422],
    [8.64, 383],
    [10.13, 357],
    [11.14, 378],
    [11.57, 363],
    [11.92, 364],
    [12.5, 480],
  ]);
  const y = smooth(t, [
    [8, 354],
    [8.91, 180],
    [9.94, 206],
    [10.68, 255],
    [11.58, 326],
    [12.42, 338],
  ]);
  return (
    <div style={{ ...box(0, 0, 1120, 630) }}>
      <Picture name={t < 11.61 ? "grid" : "sum"} w={1120} />
      <Outline x={252} y={174} w={168} h={121} soft opacity={a} />
      <Outline x={252} y={295} w={168} h={61} opacity={k} />
      <div
        style={{
          ...box(190, 382),
          ...mid,
          borderRadius: 14,
          padding: "9px 22px 12px",
          background: ink,
          color: "white",
          boxShadow: "0 5px 12px #35241320",
          fontFamily: "Consolas",
          fontSize: 26,
          transform: shift(0, 18 * (1 - k)),
          opacity: pop(t, 10.83, 0.39),
        }}
      >
        <span
          style={{ color: "#9ce4b2", fontStyle: "italic", marginRight: 19 }}
        >
          ƒx
        </span>
        =SUM(B2:B3)
      </div>
      <Cursor
        x={x}
        y={y}
        agent
        size={lerp(65, 39, ease(t, 9.6, 10.5))}
        press={t - (t < 11 ? 9.94 : 11.6)}
      />
    </div>
  );
}
function Task({ t }: { t: number }) {
  const done = t >= 26,
    excel = t >= 8.04 && t < 12.73;
  const target = done ? "ppt" : excel ? "excel" : "folder";
  const jump = excel
    ? 1 - pop(t, 8.04, 0.51)
    : t > 12 && t < 13.7
      ? 1 - pop(t, 12.73, 0.41)
      : 0;
  const previewScale = 786 / (done ? 1152 : 1120);
  return (
    <div style={{ ...box(970, 125, 850, 730), ...panel }}>
      <PanelTop
        activeText={
          done
            ? "Ready"
            : t < 7.67
              ? "Listening"
              : t < 11.65
                ? "Working"
                : "Verified"
        }
        working={!done && t < 11.65}
      />
      <TargetRow target={target} />
      <div
        style={{
          ...box(32, 171, 786, 442),
          background: "white",
          borderRadius: 27,
          overflow: "hidden",
          boxShadow: "0 0 0 1px #23212c09",
        }}
      >
        <div
          style={{
            ...box(0, 0),
            transformOrigin: "0 0",
            transform: shift(0, jump * 66) + scale(previewScale),
            opacity: 1 - 0.64 * jump,
          }}
        >
          {done ? (
            <>
              <Picture name="big" w={1152} />
              <Cursor
                agent
                tag="Duet"
                x={721 + 54 * ease(t, 29, 31.52)}
                y={357 + 60 * ease(t, 29.62, 31.09)}
                size={78}
                press={t - 29.47}
              />
            </>
          ) : excel ? (
            <Sum t={t} />
          ) : (
            <Directory t={t} report={t > 12.7} />
          )}
        </div>
      </div>
      <div
        style={{
          ...box(36, 630, 772, 65),
          ...row,
          fontFamily: type,
          fontSize: 25,
          color: "#424750",
        }}
      >
        <span style={{ opacity: 0.62, marginRight: 23 }}>
          {excel ? "Sheet 1 of 1" : "Page 1 of 1"}
        </span>
        {done
          ? "1 change verified"
          : excel
            ? t > 11.62
              ? "1 change verified"
              : "Reading Income statement.xlsx"
            : t < 7.7
              ? "Project files"
              : t < 8.04
                ? "Selected Income statement.xlsx"
                : "Monthly review.pptx"}
        <svg
          width="116"
          height="46"
          style={{ marginLeft: "auto" }}
          stroke="#989ca5"
          fill="none"
          strokeWidth={2}
        >
          <rect x={9} y={11} rx={2} width={6} height={24} />
          <rect x={23} y={11} rx={2} width={6} height={24} />
          <rect x={77} y={12} rx={3} width={22} height={22} />
        </svg>
      </div>
    </div>
  );
}
export const Desk: React.FC<{ returning?: boolean; poster?: boolean }> = ({
  returning = false,
  poster = false,
}) => {
  const local = useSec();
  const t = poster ? 30.9 : local + (returning ? 28.7 : 1.5);
  const enter = ease(t, 1.53, 2.18);
  const first = 1 - ease(t, 3.74, 4.55);
  const dir = ease(t, 5.67, 6.81) - ease(t, 8.05, 8.95);
  const sheet = ease(t, 9.53, 10.45) - ease(t, 12.23, 12.96);
  const report = ease(t, 12.32, 13.07);
  const back = returning && !poster ? 1 - ease(t, 28.73, 29.53) : 0;
  const leave = poster ? 0 : ease(t, 31.27, 32.04);
  const s = poster
    ? 0.88
    : returning
      ? 1 + back * 0.605 - leave * 0.29
      : 1 + 0.5 * first + 0.55 * dir + 1.31 * sheet + 0.51 * report;
  const anchorX = poster
    ? 960
    : returning
      ? 960 + 436 * back
      : 960 - 454 * first + 419 * dir + 312 * sheet + 370 * report;
  const anchorY = poster
    ? 500
    : returning
      ? 500 + 22.35 * back
      : 498 - 62 * first - 74 * dir - 11 * sheet - 38 * report;
  const tx = 960 - anchorX * s;
  const ty = (poster ? 659 : 486) - anchorY * s;
  return (
    <AbsoluteFill
      style={{
        opacity:
          (returning ? 1 - ease(t, 31.49, 31.99) : enter) *
          (1 - ease(back, 0.3, 1)),
        transformOrigin: "0 0",
        transform: shift(tx, ty + 710 * (1 - enter) + leave * 775) + scale(s),
      }}
    >
      <Agenda t={t} />
      <Task t={t} />
    </AbsoluteFill>
  );
};
