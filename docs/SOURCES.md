# Tucker AI — Data Sources and Limitations

All sources are free and public. Nothing is fabricated; unavailable sources
produce an honest status, never placeholder data.

| Source | What it provides | Access | Limitations |
| --- | --- | --- | --- |
| ESPN public API (`site.api.espn.com`) | Scoreboard, weekly schedule, game status/scores, venues, weather, injuries (summary), teams, rosters, athlete game logs | Public, no key | Undocumented community endpoint; availability and rate limits are not guaranteed. Game logs may be missing for some athletes. |
| nflverse `games.csv` (`github.com/nflverse/nfldata`) | Historical results for team ratings and backtesting | Public CSV | Updated on the nflverse project's own schedule — never treated as a live feed. Contains team-level results only, not player stats. |
| Public RSS news feeds | ESPN NFL, ProFootballTalk, Yahoo NFL headlines with source, timestamp, link | Public | Feed availability varies; items are "published reporting" — never treated as official designations until confirmed. |
| Kalshi public REST API (`api.elections.kalshi.com/trade-api/v2`) | Open NFL markets: bid/ask, volume, open interest, status, close time, rules | Public read; no account, no orders | May require sign-in or rate-limit in some regions; if unreachable the app says so instead of showing prices. Series coverage (KXNFLGAME/KXNFLPLAY/KXNFLOPT) depends on what Kalshi lists. |

## Conflict resolution

- Official designations (ESPN injury reporting) outrank published news items.
- Timestamps are compared; the app flags rather than silently resolves.
- Every important fact is traceable: source, timestamp and reliability are shown.

## Known heuristic (documented)

- Matching Kalshi tickers to games uses team abbreviations inside the ticker;
  player props are matched by title text and team. This is an approximation —
  unmatched markets are listed without model comparison rather than force-matched.
- Player props parse thresholds from market titles ("over 250.5 passing yards").
  Settlement-condition nuances are shown via each market's rules text.
