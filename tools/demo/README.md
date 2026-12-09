# Demo video recorder (F-65)

Records [docs/demo/demo.mp4](../../docs/demo/README.md) from a running full-mode stack. Every scene drives the real
app (Playwright) or runs the real command it shows; the title cards, terminal and document views are a small local page
([deck/index.html](deck/index.html)) that prints that output.

## Record

Needs Linux with Docker, Node.js 22+, Playwright's Chromium, `Xvfb`, `ffmpeg` (with libass), `jq`, and `gh` signed in
(for the CI chapter).

```bash
# 1. A fresh full-mode stack with every pricing rule on, plus the trace viewer
docker compose --profile "*" down -v
docker compose -f compose.yaml -f deploy/observability/compose.viewer.yaml \
  --env-file tools/demo/demo.env --env-file deploy/full.env --profile full --profile viewer up -d --build --wait

# 2. Record (about 8 minutes: data for the dashboard, the 6-minute take, then encoding)
cd tools/demo
npm ci
node record.cjs          # -> out/demo.mp4, out/captions.srt
DEV=1 node record.cjs    # headless dry run with short pauses: a screenshot per scene in out/shots
```

On Linux, set `OTELCOL_USER="$(id -u):$(id -g)"` before step 1 so the collector can write `observability/data`.
`COMPOSE` (default `docker compose --env-file tools/demo/demo.env --env-file deploy/full.env`), `APP_URL` (gateway,
`http://localhost:8080`) and `API_URL` (booking-api, `http://localhost:5080`) override the targets.

Then copy `out/demo.mp4` to `docs/demo/demo.mp4` and `out/captions.srt` to `docs/demo/demo.srt`, and update the
chapter times in [docs/demo/README.md](../../docs/demo/README.md) from the caption times the script prints.

## Notes

- Sign-in is limited to 5 a minute per address (ADR 0016): the script signs in four users through the API before the
  recording and takes guest1's token from the browser's own sign-in, and it waits out a 429 if an earlier run used
  the budget.
- The rate-limit scene counts the searches the walkthrough itself made in the last minute, so it shows fewer than 30
  successes before the 429s.
- The video is 1920x1080: Chromium at 125 % in a 1536x768 window, with the captions in the band underneath.
