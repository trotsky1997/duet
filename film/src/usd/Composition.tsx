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
      <Sequence name="Two pointers" durationInFrames={62}>
        <Bookend />
      </Sequence>
      <Sequence name="Agenda and revenue" from={45} durationInFrames={360}>
        <Desk />
      </Sequence>
      <Sequence name="May vs April" from={472} durationInFrames={222}>
        <May />
      </Sequence>
      <Sequence name="Hold on" from={405} durationInFrames={81}>
        <Interruption />
      </Sequence>
      <Sequence name="Two windows" from={861} durationInFrames={101}>
        <Desk returning />
      </Sequence>
      <Sequence name="Monthly review" from={673} durationInFrames={215}>
        <Report />
      </Sequence>
      <Sequence name="Duet signature" from={950} durationInFrames={130}>
        <Bookend outro />
      </Sequence>
      <Sequence name="Dialogue" durationInFrames={1080}>
        <Dialogue />
      </Sequence>
      <Audio src={staticFile("dub-usd.wav")} />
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
      <span style={{ fontFamily: type, fontSize: 54, fontWeight: 610 }}>
        Jump in anytime. Your mouse stays yours.
      </span>
    </div>
  </AbsoluteFill>
);
export const MyComposition = () => (
  <>
    <Composition
      id="DuetUSD"
      width={1920}
      height={1080}
      fps={30}
      durationInFrames={1080}
      component={Film}
    />
    <Still id="CoverUSD" width={1920} height={1080} component={Poster} />
  </>
);
