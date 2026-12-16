import { MyComposition } from "./Composition";
import { MyComposition as EnglishUSD } from "./usd/Composition";
import { Endings } from "./en/Finale";
import { MyComposition as EnglishFilm } from "./en/Composition";

export const RemotionRoot: React.FC = () => {
  return (
    <>
      <MyComposition />
      <EnglishFilm />
      <EnglishUSD />
      <Endings />
    </>
  );
};
