# Champion classifier

Copied unchanged from [danthi123/LoLProxChat](https://github.com/danthi123/LoLProxChat) `models/` (AGPL-3.0).
`.github/workflows/model-watch.yml` reads and rewrites the two lines below: keep their format.

Patch: 16.24.1
Source commit: c1d9465a5e64125e7b786ad10806be82ef08bc77

- LoLProxChat v0.5.26, "refresh champion classifier for game patch 16.24.1" (2026-12-10)
- `champion_classifier.onnx`: input `input` [N, 3, 32, 32] RGB / 255 (no mean/std), output `logits` [N, 173]
- `champion_labels.json`: index → scraper folder name (`"Nunu _ Willump"`, `"Dr_ Mundo"`), see `ChampionLabels.cs`
- `champion-classifier-metrics.json`: his scores on synthetic icons (top-1 70 %, top-5 88 %), not real captures
