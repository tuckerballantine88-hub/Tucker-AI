# Tucker AI — Statistical Model Documentation (TAI-1.0.0)

All probabilities shown in the app come from this documented engine — never from
the AI model, which only interprets and explains results.

## Team model

- Ratings are rolling 8-game averages of points scored (offense) and allowed
  (defense), built from nflverse `games.csv` results.
- **Leakage protection:** a rating for any moment in time only uses games
  completed *before* that moment. The backtester enforces this chronologically.
- Teams with insufficient history use league defaults (22.5 scored/allowed) and
  are labeled "small sample - wide uncertainty" in the UI.
- Home-field advantage: +1.5 points (0 at neutral site). Documented constant,
  configurable in code.

## Game simulation (Monte Carlo)

- Expected team score = average of own offense and opponent defense rating,
  plus home advantage, minus injury/weather adjustments.
- Score sigma = 9.5 points. Each team draws `0.6*z_team + 0.8*z_env` where `z_env`
  is a shared game-environment draw — this correlates both scores (totals and
  spreads are simulated jointly, never independently).
- Injuries adjust expected offense (documented approximations of historical
  impact): confirmed starting QB out −6.5; QB questionable −1.0; RB1/WR1 out
  −1.5; OL injuries −2.0.
- Weather: wind ≥ 12 mph −1.5 per team; precipitation −1.0.
- Ties broken by coin flip inside the simulation.

## Player model (conditional and correlated)

- Passing volume = team plays × pass rate × QB attempt share. Pass rate reacts
  to game script (trailing teams pass more; leading teams run more).
- Rush volume = plays × (1 − pass rate) × carry share; receiving volume = plays
  × pass rate × target share. Both share the same play-count draw (correlation).
- Receiver target shares **renormalize** when a WR1 is unavailable — injuries
  redistribute opportunity rather than delete it; a share of it also flows to the
  running back room.
- A backup QB throws with reduced efficiency (−1.3 yds/attempt).
- Yards per attempt/carry/target are sampled with documented spread; touchdowns
  use Poisson rates scaled to volume.
- Parlay-style multiplication is never applied unless independence is justified
  — these outcomes are structurally correlated and simulated jointly.

## Market math

- Implied probability = executable ask price / 100. Last-traded prices are never
  treated as executable.
- Fees: Kalshi's published schedule ≈ 7% of P×(1−P) per contract (estimated,
  shown as an estimate).
- EV per YES contract = p×(payout − cost) − (1−p)×cost, with fee included.
- Opportunity classification requires: executable ask price, spread ≤ 4c
  (Strong) / ≤ 6c (any), volume ≥ 100. Live projections shrink toward 50% (10%)
  to reflect remaining-game uncertainty.
- Stake suggestions (off by default): quarter-Kelly, conservative, educational.

## Uncertainty, honestly

- Sampling uncertainty (narrower with more trials) is reported separately from
  model uncertainty (input quality). A tight Monte Carlo interval never implies
  the real world is predictable to that precision.
- Every prediction stores: timestamp, seed, trial count, model version, data
  sources, assumptions, market price. History is never rewritten.
- Performance metrics carry Wilson 95% intervals and sample sizes; backtest and
  live results are always reported separately.
