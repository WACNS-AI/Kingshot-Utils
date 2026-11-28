# Kingshot Advisor roadmap

The Advisor should tell players what to do next, when to do it, and why. Recommendations adapt to the saved account, kingdom, event schedule, and playstyle. The Advisor recalculates the plan as those inputs change. Players choose and perform the actions in Kingshot.

## 1. Daily action plan and account freshness

Add a **Today** panel to the existing Advisor layout. Keep the current visual design and reuse the T9/T10 planner for upgrade prerequisites.

| Area | Suggested specification |
|---|---|
| Account inputs | Support multiple saved accounts. Let players enter or edit their governor ID, kingdom, building levels and timers, builders, research and queues, troops by tier and type, resources, speedups, heroes, and governor gear. Keep unknown values unset. |
| MightPulse refresh | Fill supported fields and show the source and last refresh time for each. Preserve manual overrides until the player resets them. Flag missing or stale inputs when they could change the advice. |
| Preferences | Save Event, KvK, or Balanced per account. Support a target, an optional target date, and resource and speedup reserves. |
| Daily recommendations | Show up to three ranked actions. Each includes the next step, when to act, why it ranks there, and any blocker. Let players complete or defer an action. |
| Recalculation | Re-rank after a refresh, relevant edit, queue timer completion, action completion, or scoring-window change. Preserve completed steps where they still apply. |

Check prerequisites, queue availability, and affordability before ranking feasible actions. Event favors confirmed scoring opportunities. KvK favors readiness by the target date. Balanced favors steady progress while honoring reserves. Show assumptions or request the specific input when missing data could reverse the recommendation.

**Acceptance check.** With Town Center 25 already upgrading, the Advisor recognizes the running upgrade, recommends work for an available queue, and identifies the next prerequisite or material shortage. Switching from Balanced to KvK can change the ranking, and the explanation says why.

## 2. Event spending planner

- Show the next known event or stage for the account's kingdom, with start and end times, scoring rules, source, and confirmation status. Reuse the existing calendar where it has coverage. Support manually entered schedules and scoring rules.
- Compare spending now, saving for the event, and spending only enough to reach a reward milestone. Show the resources and speedups used, the remaining inventory, estimated points, and reachable milestones for each scenario.
- Tie point estimates to the scoring rules used. When schedules or scoring weights are missing, show the calculations the available inputs support and identify the missing information.

**Acceptance check.** A player can see how many training speedups they need for a confirmed reward milestone, whether that spend respects their KvK reserve, and what they gain by waiting.

## 3. Progress history and goal forecasts

- Save dated account snapshots and completed actions. Show changes in buildings, troops, resources, and speedups since the previous snapshot.
- Forecast a goal date range from known prerequisites, queue timers, and available inventory. Include resource income when sufficient history or a manual estimate is available.
- Explain why the forecast changed and surface the current bottleneck. For example, a prerequisite may finish early while stone still determines the next start date.

**Acceptance check.** After a queue timer or resource balance changes, the Advisor explains why the goal date moved and which action would move it forward.

## 4. Deployment and performance

Start this work alongside Phase 1.

- Add a post-deploy smoke test with a dedicated test account. Verify sign-in, saving and reloading an account, plan generation, and access controls between accounts.
- Measure Advisor page and plan-generation latency, MightPulse calls per refresh, refresh failures, and cache hit rate. Use the baseline to choose what to optimize.
- Deduplicate overlapping refreshes and reuse fresh provider data where appropriate. Keep account-specific data private and preserve manual overrides through refresh and cache expiry.

**Acceptance check.** A release can verify the core Advisor flow end to end, and performance changes can be measured against a baseline.

## First release

Ship the Today panel, saved preferences and reserves, field freshness, manual override protection, and up to three ranked actions using the existing goal planner. Add event scoring once the Advisor can reliably distinguish confirmed rules from estimates.
