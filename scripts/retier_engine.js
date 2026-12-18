// P6 re-tier engine: the whole game (Physics, Chemistry, Biology, Engineering) as one sequence of prestige runs.
// Written once in JS: scripts/retier_sim.py runs it through node for --report / scenarios, and the Re-tier Lab page
// (scripts/retier_lab_template.html) runs the same file in the browser, so the two cannot drift.
//
// Physics -> Biology nodes use the prestige_plan.py model (simulate(): entropy, 5 buildings on the best recipe, every
// world reached earning at once, shop levels). Engineering (the crew world) runs through crew_sim_engine.js: the run
// researches up to ore_prospecting on entropy, then the crew sim plays the money economy to the target research (and
// the Dyson Sphere's 5 stages on the final run).
//
// The planner is greedy and gate-aware: each run goes as far as it can (stops before a wall gate it can't pass, a
// delivery stage not yet earned, an economic wall whose single research takes longer than WallMin active minutes, or
// the MaxRunH cap), then spends its prestige currency: gate levels first, then the shop level with the shortest
// payback in ✦/day.
var Retier = (function () {
  "use strict";
  // node: require the crew engine; browser / Web Worker: crew_sim_engine.js is loaded first and defines CrewSim.
  var CS = (typeof module !== "undefined" && typeof require !== "undefined")
    ? require("./crew_sim/crew_sim_engine.js") : (typeof CrewSim !== "undefined" ? CrewSim : null);

  // ── Levers ──────────────────────────────────────────────────────────────────────────────────────────────────
  // L = { I: {input overrides}, worldCost: {1..4: x}, blockCost: {block: x}, nodeCost: {id: x},
  //       crew: {crew_sim param overrides}, planner: {WallMin, WallRepeats, MaxRunH, MaxRuns, PaybackDays} }
  var PLANNER = { WallMin: 75, WallRepeats: 3, MaxRunH: 30, MaxRuns: 90, PaybackDays: 30, CrewSim: 1 };

  function merged(D, L) {
    L = L || {};
    var I = Object.assign({}, D.inputs, L.I || {});
    var pl = Object.assign({}, PLANNER, L.planner || {});
    var wc = L.worldCost || {}, bc = L.blockCost || {}, nc = L.nodeCost || {}, gx = L.gateX || {};
    var R = D.research.map(function (r) {
      var x = (wc[r.rworld] || 1) * (bc[r.block] || 1) * (nc[r.id] || 1);
      // Model-only cost levers of prestige_plan.py: LateCost on nodes earned while 2+ worlds run, speedup ^ Reprice.
      var cf = (r.late && I.LateCost ? I.LateCost : 1) * Math.pow(r.speedup || 1, I.Reprice || 0);
      // Gate depth: the shop levels a wall gate asks for, x gateX of the research's world (rounded up, capped at max).
      var g = gx[r.rworld] || 1;
      var needs = g === 1 ? r.needs : (r.needs || []).map(function (q) {
        return [q[0], Math.min(D.upgrades[q[0]].costs.length, Math.ceil(q[1] * g - 1e-9))];
      });
      return Object.assign({}, r, { cost: r.cost * x * cf, costX: x, needs: needs });
    });
    var crewP = Object.assign({}, D.crew.defaults, D.crew.game, L.crew || {});
    return { I: I, R: R, pl: pl, crewP: crewP, L: L };
  }

  function shopFactors(lv, I, step) {
    var mr = lv[0], ro = lv[1], al = lv[2], qy = lv[3], ign = lv[8], fy = lv[9], ne = lv[10], sp = lv[11],
        cat = lv[12], gm = lv[13], fh = lv[14], pr = lv[15];
    return {
      N: I.LiveBonuses ? (1 + step * al) * (1 + step * qy) : 1,
      O: 1 - (I.Wired ? 0.05 * mr : 0),
      roF: 1 - 0.05 * ro,
      ign: ign,
      wf: [1, (1 + 0.15 * fy) * (1 + 0.1 * ne), (1 + I.SpringEff * 0.2 * sp) * (1 + 0.15 * cat), 1 + 0.15 * gm,
           (1 + 0.15 * fh) * (1 + 0.1 * pr), 1]
    };
  }

  // Seconds of active play to earn node r (prestige_plan.simulate's `earn`).
  function earnSec(r, f, I) {
    var paid = 0;
    if (I.AllWorlds && r.wr) for (var w = 1; w <= 5; w++) paid += (r.wr[w] || 0) * f.wf[w] * (w === 1 && r.wopen ? 1 + 0.25 * f.ign : 1);
    var bsec = paid > 0 ? r.cost / paid : r.cost / r.rate / (r.open ? 1 + 0.25 * f.ign : 1) / (f.wf[r.world] || 1);
    return bsec * f.O * (1 + I.Overhead) / (I.Buildings * f.N);
  }

  // The entropy part of a run to node count k (nodes 0..k-1): prestige_plan.simulate's inner loop.
  function entropyRun(M, D, lv, k) {
    var I = M.I, R = M.R, f = shopFactors(lv, I, D.shopStep);
    var P = 0, gap = 0, gapNode = "", wait = 0, timer = 0, nw = 0, gated = false;
    for (var j = 0; j < k; j++) {
      var r = R[j], e = earnSec(r, f, I);
      P += e;
      if (e > gap) { gap = e; gapNode = r.id; }
      var w = (j ? R[j - 1].timer : 0) * f.roF - e; if (w > 0) wait += w;
      timer += r.timer * f.roF;
      nw += r.cost * f.O * (1 + I.Overhead);
      gated = gated || !!r.gated;
    }
    return { P: P / 3600, gap: gap / 60, gapNode: gapNode, wait: wait / 3600, timer: timer / 3600,
             nw: nw + I.StartE + 250 * lv[5], gated: gated, f: f };
  }

  function starsOf(nw, echo, I) {
    return nw >= I.PBase * I.PWall ? Math.floor(Math.floor(Math.log10(nw / I.PBase) * I.PScale) * (1 + 0.05 * echo)) : 0;
  }

  function dayModel(I) {
    var gapH = (24 - I.ActiveMin / 60) / I.Sessions;
    var ads = Math.min(I.AdCap, (I.Sessions + Math.floor(I.ActiveMin / I.AdCooldown)) * I.AdWatch);
    return { gapH: gapH, adH: ads * I.AdReward / 60 };
  }
  function daysFor(P, timer, lv, I, dm) {
    var idleRate = Math.min(1, 0.2 + 0.05 * lv[7]), idleCap = Math.min(12, I.IdleBaseH + 0.5 * lv[6]);
    var daily = I.ActiveMin / 60 + I.Sessions * Math.min(dm.gapH, idleCap) * idleRate;
    return Math.max(P / (daily + dm.adH), timer / 24);
  }

  // ── Crew runs ───────────────────────────────────────────────────────────────────────────────────────────────
  var crewCache = {};
  function crewKey(o) { return JSON.stringify(o); }
  // Cost lever ratio per research id (world/block/node levers x LateCost x Reprice), applied to the crew sim's $ costs.
  function costRatios(D, M) {
    var out = {};
    M.R.forEach(function (r, j) { out[r.id] = r.cost / D.research[j].cost; });
    return out;
  }
  function crewData(D, M) {
    var ratio = costRatios(D, M), CD = Object.assign({}, D.crew.data);
    CD.research = D.crew.data.research.map(function (r) {
      return Object.assign({}, r, { cost_e: r.cost_e * (ratio[r.id] || 1) });
    });
    return CD;
  }
  function crewCostKey(D, M) {
    var ratio = costRatios(D, M);
    return D.crew.data.research.map(function (r) { return Math.round((ratio[r.id] || 1) * 1e6); });
  }

  // Crew part of a run whose target node index (0-based) is past the entry research. Returns null if the crew sim is
  // off (the planner then uses the entropy model for the segment as a quick estimate).
  function crewRun(M, D, lv, kTarget, mega) {
    var I = M.I, R = M.R, e = D.entryIdx;
    var pre = entropyRun(M, D, lv, e + 1);                   // Physics .. ore_prospecting, on entropy
    var f = pre.f, seg = 0;
    for (var j = e + 1; j <= kTarget; j++) seg += R[j].cost * f.O * (1 + I.Overhead);
    var levels = {};
    D.upgrades.forEach(function (u, i) { levels[u.id] = lv[i]; });
    var T = { target: mega ? "megastructure" : R[kTarget].id, levels: levels, echo: lv[4],
              nwOther: pre.nw, thresholdNW: seg, researchDiscount: f.O, timerMult: f.roF,
              engMult: 1 + 0.1 * lv[15], pBase: I.PBase, pScale: I.PScale, pWall: I.PWall };
    var P = Object.assign({}, M.crewP, { workMult: f.N * (1 + 0.15 * lv[14]) });
    // Research costs in the crew world follow the same cost levers as every other world.
    var key = crewKey([T, P, crewCostKey(D, M)]);
    var r = crewCache[key];
    if (!r) {
      var CD = crewData(D, M);
      r = CS.simulate(P, CD, T, false);
      // Known crew_sim edge (2026-12-11): at some exact shop-level mixes its chain planner never makes the 2 goods a
      // research asks for (seen: Plasma Containment Rings for Structures) and the run idles to maxHours. A player
      // would just build them, so re-run without research goods and flag the run (goodsRetry) instead of a stall.
      var retried = false;
      if ((mega ? r.mega_h : r.prestige_h) == null && P.goodsShare > 0) {
        var r2 = CS.simulate(Object.assign({}, P, { goodsShare: 0 }), CD, T, false);
        if ((mega ? r2.mega_h : r2.prestige_h) != null) { r = r2; retried = true; }
      }
      r.goodsRetry = retried;
      r = { prestige_h: r.prestige_h, mega_h: r.mega_h, stars: r.stars, met_stars: r.met_stars, research_h: r.research_h,
            research_start_h: r.research_start_h, stage_h: r.stage_h, crew_total: r.crew_total, goodsRetry: r.goodsRetry,
            strike_paydays: r.strike_paydays, lifetime: r.lifetime };
      crewCache[key] = r;
    }
    var h = mega ? r.mega_h : r.prestige_h, stall = h == null;
    if (stall) h = P.maxHours;
    // Longest earning wait between crew unlocks: a research's start (money and goods ready) minus the previous
    // research's completion, the crew-world match of the entropy model's `earn` (research timers excluded there too).
    var g = 0, gNode = "", prevDone = 0;
    D.crew.data.research.forEach(function (cr) {
      var s = r.research_start_h[cr.id], d = r.research_h[cr.id];
      if (s == null) return;
      if (s - prevDone > g) { g = s - prevDone; gNode = cr.id; }
      if (d != null) prevDone = d;
    });
    var gapMin = Math.max(pre.gap, g * 60);
    return { P: pre.P + h, crewH: h, gap: gapMin, gapNode: g * 60 > pre.gap ? gNode : pre.gapNode,
             timer: pre.timer, nw: pre.nw + r.lifetime * P.prestigeConv, stars: r.stars, stall: stall,
             crew: r.crew_total, strikes: r.strike_paydays, stage_h: r.stage_h, research_h: r.research_h, goodsRetry: !!r.goodsRetry };
  }

  // ── Gates ───────────────────────────────────────────────────────────────────────────────────────────────────
  function locked(r, lv) {
    return (r.needs || []).some(function (q) { return (lv[q[0]] || 0) < q[1]; });
  }
  // stageGates: [first # of the world's research (1-based), first # of the delivering world, stages]
  function early(D, I, k1, runNo, reached, gated) {
    if (gated && runNo < I.GateRuns) return true;
    return (D.stageGates || []).some(function (g) {
      return k1 >= g[0] && reached.concat([k1]).filter(function (x) { return x >= g[1]; }).length < g[2];
    });
  }
  function tierOf(D, maxReached) {
    var t = 1;
    for (var tier = 2; tier <= 5; tier++) if (D.tierAt[tier] != null && maxReached >= D.tierAt[tier]) t = tier;
    return t;
  }

  // ── One run, either a fixed target (plan mode) or the planner's choice ─────────────────────────────────────
  function evalRun(M, D, lv, k, useCrew) {
    var I = M.I, last = M.R.length;
    var crew = useCrew && k - 1 > D.entryIdx;
    var mega = crew && k === last && D.megaOnLast;
    if (crew) {
      var c = crewRun(M, D, lv, k - 1, mega);
      return { P: c.P, gap: c.gap, gapNode: c.gapNode, timer: c.timer, nw: c.nw, stars: c.stars, crew: c, mega: mega };
    }
    var e = entropyRun(M, D, lv, k);
    return { P: e.P, gap: e.gap, gapNode: e.gapNode, timer: e.timer, nw: e.nw, stars: starsOf(e.nw, lv[4], I),
             wait: e.wait, gated: e.gated, crew: null, mega: false };
  }

  function chooseTarget(M, D, lv, runNo, reached, maxReached, wallHits) {
    var I = M.I, R = M.R, pl = M.pl, f = shopFactors(lv, I, D.shopStep);
    var P = 0, nw = I.StartE + 250 * lv[5], k = 0, gated = false, stop = { reason: "end", node: null };
    var wallNw = I.PBase * I.PWall;
    for (var j = 0; j < R.length; j++) {
      var r = R[j], e = earnSec(r, f, I);
      gated = gated || !!r.gated;
      if (locked(r, lv)) { stop = { reason: "gate", node: j }; break; }
      if (early(D, I, j + 1, runNo, reached, gated)) { stop = { reason: "stage", node: j }; break; }
      if (nw >= wallNw && j >= maxReached && e / 60 > pl.WallMin && (wallHits[j] || 0) < pl.WallRepeats) {
        stop = { reason: "wall", node: j }; break;
      }
      if (nw >= wallNw && j >= maxReached && (P + e) / 3600 > pl.MaxRunH && (wallHits[j] || 0) < pl.WallRepeats) {
        stop = { reason: "cap", node: j }; break;
      }
      P += e; nw += r.cost * f.O * (1 + I.Overhead); k = j + 1;
    }
    return { k: Math.max(1, k), stop: stop };
  }

  // Payback in days of one more level of upgrade u: its cost / the gain in ✦ per day on a reference run to k.
  function payback(M, D, lv, u, k, dm) {
    var base = evalRun(M, D, lv, k, false), lv2 = lv.slice(); lv2[u]++;
    var nxt = evalRun(M, D, lv2, k, false);
    var r0 = base.stars / daysFor(base.P, base.timer, lv, M.I, dm), r1 = nxt.stars / daysFor(nxt.P, nxt.timer, lv2, M.I, dm);
    var cost = D.upgrades[u].costs[lv[u]];
    return r1 > r0 ? cost / (r1 - r0) : Infinity;
  }

  function buy(D, lv, u, bank) {
    var c = D.upgrades[u].costs[lv[u]];
    if (c == null || c > bank) return -1;
    lv[u]++; return c;
  }

  // ── The whole game ──────────────────────────────────────────────────────────────────────────────────────────
  // opts: { useCrew: true/false, fixedPlan: [{target, levels}] (plan mode: replay prestige_plan.PLAN) }
  function run(D, L, opts) {
    opts = opts || {};
    var M = merged(D, L), I = M.I, R = M.R, pl = M.pl, dm = dayModel(I);
    var useCrew = opts.useCrew != null ? opts.useCrew : !!pl.CrewSim;
    var idx = {}; R.forEach(function (r, j) { idx[r.id] = j + 1; });
    // Until Engineering first opens, the research that later runs beside it costs its full price (retier_sim.opening_stretch):
    // the same order and indexes, cut at the research whose item opens the world.
    var mainD = D, mainM = M, opened = !D.opening;
    if (!opened) { D = Object.assign({}, D, { research: D.opening.research, opening: null }); M = merged(D, L); R = M.R; }
    var lv = D.upgrades.map(function () { return 0; });
    var bank = 0, cum = 0, active = 0, reached = [], maxReached = 0, wallHits = {}, runs = [];
    var nRuns = opts.fixedPlan ? opts.fixedPlan.length : pl.MaxRuns;
    for (var i = 0; i < nRuns; i++) {
      var runNo = i + 1, spend = 0, bought = [], k, stop;
      if (opts.fixedPlan) {
        var p = opts.fixedPlan[i];
        p.levels.forEach(function (x, u) {
          for (var a = lv[u]; a < x; a++) spend += D.upgrades[u].costs[a] || 0;
        });
        lv = p.levels.slice(); bank -= spend; k = idx[p.target]; stop = { reason: "plan", node: null };
      } else {
        // 1. Target with what we own, then spend: gate levels for the wall ahead, then the best payback.
        var t0 = chooseTarget(M, D, lv, runNo, reached, maxReached, wallHits);
        var tier = tierOf(D, maxReached);
        // the next wall gate at or past this run's stop (bought ahead, so the run that reaches it can pass)
        var gNode = -1;
        for (var gj = t0.stop.node != null ? t0.stop.node : R.length; gj < R.length; gj++) if (locked(R[gj], lv)) { gNode = gj; break; }
        if (gNode >= 0) {
          (R[gNode].needs || []).forEach(function (q) {
            while (lv[q[0]] < q[1] && D.upgrades[q[0]].tier <= tier) {
              var c = buy(D, lv, q[0], bank); if (c < 0) break; bank -= c; spend += c; bought.push(q[0]);
            }
          });
        }
        var guard = 0;
        while (guard++ < 40) {
          var kRef = chooseTarget(M, D, lv, runNo, reached, maxReached, wallHits).k;
          var best = -1, bestP = pl.PaybackDays;
          for (var u = 0; u < lv.length; u++) {
            var c2 = D.upgrades[u].costs[lv[u]];
            if (c2 == null || c2 > bank || D.upgrades[u].tier > tier) continue;
            var pb = payback(M, D, lv, u, kRef, dm);
            if (pb < bestP) { bestP = pb; best = u; }
          }
          if (best < 0) break;
          var c3 = buy(D, lv, best, bank); bank -= c3; spend += c3; bought.push(best);
        }
        var t1 = chooseTarget(M, D, lv, runNo, reached, maxReached, wallHits);
        k = t1.k; stop = t1.stop;
        if ((stop.reason === "wall" || stop.reason === "cap") && stop.node != null) wallHits[stop.node] = (wallHits[stop.node] || 0) + 1;
      }
      var ev = evalRun(M, D, lv, k, useCrew);
      var days = daysFor(ev.P, ev.timer, lv, I, dm);
      cum += days; active += ev.P;
      bank += ev.stars;
      var gate = "OK";
      var gatedAny = R.slice(0, k).some(function (r) { return r.gated; });
      if (early(D, I, k, runNo, reached, gatedAny)) gate = "EARLY";
      else if (R.slice(0, k).some(function (r) { return locked(r, lv); })) gate = "LOCKED";
      if (opts.onRun) opts.onRun(runNo, R[k - 1].id);
      // world = the furthest world this run reaches (Physics research keeps coming between Chemistry's)
      var wmax = 1; for (var q = 0; q < k; q++) if (R[q].rworld > wmax) wmax = R[q].rworld;
      runs.push({ run: runNo, target: R[k - 1].id, k: k, world: wmax, active_h: ev.P, gap_min: ev.gap,
                  gap_node: ev.gapNode, timer_h: ev.timer, nw: ev.nw, stars: ev.stars, spend: spend, bank: bank,
                  days: days, cum_days: cum, levels: lv.slice(), bought: bought, stop: stop.reason,
                  stop_node: stop.node != null ? R[stop.node].id : "", gate: gate, crew: ev.crew ? {
                    h: ev.crew.crewH, stall: ev.crew.stall, size: ev.crew.crew, strikes: ev.crew.strikes,
                    goodsRetry: ev.crew.goodsRetry,
                    stage_h: ev.crew.stage_h, research_h: ev.crew.research_h } : null, mega: ev.mega });
      reached.push(k); maxReached = Math.max(maxReached, k);
      if (!opened) {
        if (k >= mainD.opening.k) { opened = true; D = mainD; M = mainM; R = M.R; wallHits = {}; }
        continue;
      }
      if (!opts.fixedPlan && k >= R.length) break;
    }
    return summarize(mainD, mainM, runs);
  }

  function summarize(D, M, runs) {
    var I = M.I, worlds = {};
    runs.forEach(function (r) {
      for (var w = 1; w <= 4; w++) {
        var first = D.worldFirst[w];
        if (first != null && r.k > first && worlds[w] == null) worlds[w] = r.cum_days - r.days;
      }
    });
    var done = runs.length && runs[runs.length - 1].k >= M.R.length;
    var over = runs.filter(function (r) { return r.gap_min > I.GapTarget; });
    var worst = runs.reduce(function (a, r) { return r.gap_min > (a ? a.gap_min : -1) ? r : a; }, null);
    return {
      runs: runs,
      headline: {
        runs: runs.length, active_h: runs.reduce(function (a, r) { return a + r.active_h; }, 0),
        days: runs.length ? runs[runs.length - 1].cum_days : 0, cleared: done,
        over_gap: over.length, worst_gap: worst ? worst.gap_min : 0, worst_gap_node: worst ? worst.gap_node : "",
        worst_gap_run: worst ? worst.run : 0, stalls: runs.filter(function (r) { return r.crew && r.crew.stall; }).length,
        goods_retries: runs.filter(function (r) { return r.crew && r.crew.goodsRetry; }).length,
        world_entry_day: worlds
      }
    };
  }

  function clearCache() { crewCache = {}; }
  return { run: run, merged: merged, entropyRun: entropyRun, PLANNER: PLANNER, clearCache: clearCache };
})();
if (typeof module !== "undefined") module.exports = Retier;
