# Duet film

Use Node.js 24 and pnpm on Windows. The project includes prepared audio and graphics, so previewing the animation does not require Office or a local voice model.

```powershell
pnpm install --frozen-lockfile
pnpm dev
```

| Composition | Content |
| --- | --- |
| `DuetUSD` · `CoverUSD` | Current English intro and cover using US dollars |
| `Duet` · `Cover` | Chinese intro and cover |
| `DuetEndEn` · `DuetEndZh` | Animated sign-offs |
| `DuetEN` · `CoverEN` | Earlier English version with Chinese currency, kept for reference |

```powershell
pnpm exec remotion render src/index.ts DuetUSD out/intro-us.mp4
pnpm exec remotion render src/index.ts DuetEndEn out/end-us.mp4
```

The [final videos](../media) combine the 36-second introduction with native window recordings and the animated sign-off. Live footage comes from the [desktop recorder](../desktop/en-US/README.md). The Remotion project covers the animated material only.

[中文工程说明](编辑说明.md)
