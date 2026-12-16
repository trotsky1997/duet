import {
  AbsoluteFill,
  Audio,
  Composition,
  Sequence,
  staticFile,
  Still,
} from "remotion";
import {
  box,
  Dialogue,
  face,
  ink,
  mid,
  type,
  useSec,
  Wallpaper,
  Wordmark,
} from "./Design";
import { Desk } from "./Desk";
import { Bookend, Interruption } from "./Logotype";
import { May, Report } from "./Results";

const style = {
  fontFamily: face,
  color: ink,
  background: "#fae5ce",
  overflow: "hidden",
} as const;
const Film: React.FC = () => {
  const now = useSec();
  return (
    <AbsoluteFill style={style}>
      <Wallpaper t={now} />
      <Sequence name="双光标开场" durationInFrames={62}>
        <Bookend />
      </Sequence>
      <Sequence name="议程与收入表" from={45} durationInFrames={360}>
        <Desk />
      </Sequence>
      <Sequence name="五月与环比" from={472} durationInFrames={222}>
        <May />
      </Sequence>
      <Sequence name="等一下" from={405} durationInFrames={81}>
        <Interruption />
      </Sequence>
      <Sequence name="同时完成" from={861} durationInFrames={101}>
        <Desk returning />
      </Sequence>
      <Sequence name="切换到月度汇报" from={673} durationInFrames={215}>
        <Report />
      </Sequence>
      <Sequence name="Duet 声标" from={950} durationInFrames={130}>
        <Bookend outro />
      </Sequence>
      <Sequence name="中文对白" durationInFrames={880}>
        <Dialogue />
      </Sequence>
      <Audio src={staticFile("mix.wav")} />
    </AbsoluteFill>
  );
};
const Poster = () => (
  <AbsoluteFill style={style}>
    <Wallpaper t={3.8} />
    <Desk returning poster />
    <div style={{ ...box(0, 82, 1920, 160), ...mid, gap: 56 }}>
      <Wordmark size={122} />
      <div style={{ height: 78, width: 2, background: "#30262152" }} />
      <span style={{ fontFamily: type, fontSize: 64, fontWeight: 610 }}>
        随时插话，鼠标还是你的。
      </span>
    </div>
  </AbsoluteFill>
);
export const MyComposition = () => (
  <>
    <Composition
      id="Duet"
      width={1920}
      height={1080}
      fps={30}
      durationInFrames={1080}
      component={Film}
    />
    <Still id="Cover" width={1920} height={1080} component={Poster} />
  </>
);
