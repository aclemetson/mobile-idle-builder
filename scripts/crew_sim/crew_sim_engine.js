// Crew economy simulator engine (Engineering world, metalworking to the Dyson Sphere): a line-for-line port of simulate() in crew_sim.py.
// Keep the two in step: check_parity.js runs both on the same parameters.
var CrewSim = (function () {
  var ROLES = ["miner", "smelter", "forger", "operator", "transporter", "loader", "builder"];
  var SUPPORT = ["operator", "transporter", "loader", "builder"];
  var RESEARCH_ORDER = ["base_metals", "roasting", "steelmaking", "electrolysis", "light_alloys", "semiconductors",
    "superconductors", "metamaterials", "circuitry", "containment", "structures", "antimatter", "gravitics",
    "dyson_engineering"];
  var MEGA = "megastructure";

  function simulate(P, D, T, series) {
    var items = D.items, recipes = D.recipes, research = D.research;
    var itemIds = Object.keys(items);
    var nR = recipes.length;
    var K = P.moneyScale;
    var price = {};
    itemIds.forEach(function (k) { price[k] = items[k].e / K * Math.pow(1 + P.depthBonus, items[k].depth); });
    var prem = {};
    var orderItems = [];
    var supplyItems = {};
    itemIds.forEach(function (k) { if (items[k].supply) supplyItems[k] = true; });
    var unlocked = { start: true };
    var st = { t: 0, money: +P.seedGrant, life: 0, cond: 100, payT: 0, rev: 0, lab: -1, labLeft: 0, nextRes: 0,
      power: 1, minDepth: 0, deliver: P.planner < 0.5, bv: 0, prio: null, best: null,
      stage: 0, sWork: +P.stageBuildWork };

    function reprice() {
      var maxd = 0;
      for (var i = 0; i < nR; i++) {
        var r = recipes[i];
        if (unlocked[r.unlock] && r.depth > maxd) maxd = r.depth;
      }
      var mind = Math.max(0, maxd - P.orderSpan);
      itemIds.forEach(function (k) {
        var d = items[k].depth;
        prem[k] = d >= mind ? 1 + P.orderPremium * d : P.veinPrice;
      });
      orderItems = itemIds.filter(function (k) { return !items[k].supply; })
        .sort(function (a, b) { return (-price[a] * prem[a]) - (-price[b] * prem[b]); });
      st.minDepth = mind;
    }
    var producer = {};
    recipes.forEach(function (r, i) { producer[r.out] = i; });
    var proc = [];
    for (var pi = 0; pi < nR; pi++) proc.push(pi);
    proc.sort(function (a, b) { return (recipes[b].depth - recipes[a].depth) || (a - b); });
    var lv = T.levels;
    var mega = T.target === MEGA;
    var tgtId = mega ? "dyson_engineering" : T.target;
    var tgtK = RESEARCH_ORDER.indexOf(tgtId);
    var stages = D.megastructure.stages;
    var nstage = stages.length;
    var resCost = research.map(function (r) { return r.cost_e / K * P.researchCostScale * T.researchDiscount; });
    var resTimer = research.map(function (r) { return r.timer * T.timerMult * P.researchTimerScale; });
    var resOk = research.map(function (r) {
      return r.needs.every(function (n) { return (lv[n[0]] || 0) >= n[1]; });
    });
    var goodsQty = research.map(function (r, k) {
      return r.goods && P.goodsShare > 0 ? Math.ceil(P.goodsShare * resCost[k] / (items[r.goods].e / K)) : 0;
    });
    var deliv = research.map(function () { return 0; });
    var delivT = {};
    var planT = new Map();   // planner target heads per post (Map keeps number and string posts apart, in order)
    var wm0 = P.workMult * P.workRate;
    var engm = T.engMult !== undefined ? T.engMult : 1;
    var wmi = new Array(nR).fill(wm0);   // site work per recipe: prestige-shop speed x Precision (assemblies) x stage rewards
    var msEff = { out: 0, speed: 0, prestige: 0 };
    var sdel = {};                       // parts delivered to the site for the current stage
    var stageT = [];
    var sup = [0, 0];                    // supply truck: [away s left, ecosystems waiting to be unloaded]
    var supStat = [0, 0];                // trips, $ spent
    var diag = { haulS: 0, powerS: 0, ecoS: 0 };
    function setWm() {
      for (var i2 = 0; i2 < nR; i2++)
        wmi[i2] = wm0 * (recipes[i2].eng ? engm : 1) * (1 + msEff.out) * (1 + msEff.speed);
    }
    setWm();
    var slots = Math.trunc(P.slotsPerBuilding);
    var maxL = Math.trunc(P.maxLevel);
    var tapValue = (price.hematite + price.coal + price.silica) / 3;

    function sal(role, lvl) { return P["sal_" + role] * Math.pow(P.salaryGrowth, lvl - 1); }
    function wrate(lvl) { return 1 + P.promoEffect * (lvl - 1); }
    function roleOf(p) { return typeof p === "string" ? p : recipes[p].role; }
    // Python's round(): half to even
    function pyRound(v) {
      var f = Math.floor(v), d = v - f;
      if (d > 0.5) return f + 1;
      if (d < 0.5) return f;
      return f % 2 === 0 ? f : f + 1;
    }
    function mget(m, k) { return m.has(k) ? m.get(k) : 0; }

    var workers = [];   // [post, level, seq, striking]
    var seq = 0;
    var B = new Array(nR).fill(0), pending = new Array(nR).fill(0);
    var nbuilt = {};
    Object.keys(D.buildings).forEach(function (b) { nbuilt[b] = 0; });
    var plants = 1, plantsPending = 0;
    var queue = [], bays = [];
    var stock = {};
    itemIds.forEach(function (k) { stock[k] = 0; });
    var hist = [], started = {}, resTime = {}, resStart = {}, strikes = [], outSeries = [];
    var agg = {};

    function recompute() {
      var a = { rateW: new Array(nR).fill(0), rateA: new Array(nR).fill(0), cntA: new Array(nR).fill(0),
        cntW: new Array(nR).fill(0) };
      SUPPORT.forEach(function (r) { a[r + "W"] = 0; a[r + "A"] = 0; a[r + "N"] = 0; });
      var payroll = 0;
      for (var i = 0; i < workers.length; i++) {
        var w = workers[i], p = w[0], l = w[1], s = w[3];
        var rt = wrate(l);
        payroll += sal(roleOf(p), l);
        if (typeof p === "string") {
          a[p + "A"] += rt; a[p + "N"] += 1;
          if (!s) a[p + "W"] += rt;
        } else {
          a.rateA[p] += rt; a.cntA[p] += 1;
          if (!s) { a.rateW[p] += rt; a.cntW[p] += 1; }
        }
      }
      a.payroll = payroll;
      agg = a;
    }
    recompute();
    reprice();

    function totalBuildings() { var s = 0; for (var i = 0; i < nR; i++) s += B[i]; return s + plants; }
    function drawOf(power) { return power === 3 ? P.drawEVAntimatter : (power === 2 ? P.drawEVElectro : P.drawEV); }
    function sphereOn() { return unlocked.dyson_engineering === true && st.stage < nstage; }
    function stageReady() {
      var cs = stages[st.stage].costs;
      for (var i = 0; i < cs.length; i++) if ((sdel[cs[i][0]] || 0) < cs[i][1] - 1e-9) return false;
      return true;
    }
    // Parts still to be made: every remaining stage's cost less what the current stage already has on site.
    function sphereNeed() {
      var need = new Map();
      for (var s2 = st.stage; s2 < nstage; s2++) {
        stages[s2].costs.forEach(function (c) { need.set(c[0], mget(need, c[0]) + c[1]); });
      }
      need.forEach(function (v, k) { need.set(k, v - (sdel[k] || 0)); });
      return need;
    }
    function bcost(i) {
      if (i < 0) return P.plantCost * P.buildingCostScale * Math.pow(P.buildingGrowth, plants + plantsPending - 1);
      var b = recipes[i].bld;
      var n = P.growthPerRecipe >= 0.5 ? B[i] + pending[i] : nbuilt[b];
      var base = P["cost_" + b] !== undefined ? P["cost_" + b] : D.buildings[b];
      return base * P.buildingCostScale * Math.pow(P.buildingGrowth, n);
    }
    function valueAdd(i) {
      var r = recipes[i];
      var v = price[r.out] * prem[r.out];
      r.ins.forEach(function (x) { v -= x[1] * price[x[0]] * prem[x[0]]; });
      return v * wmi[i] / r.craft - sal(r.role, 1) / P.payday;
    }
    function netIncome() {
      var s = 0;
      for (var i = 0; i < hist.length; i++) s += hist[i];
      var avg = hist.length ? s / hist.length : 0;
      return avg - agg.payroll;
    }
    function labor(item, memo) {
      if (item in memo) return memo[item];
      if (supplyItems[item]) { memo[item] = P.supplyPrice * price[item]; return memo[item]; }
      var r = recipes[producer[item]];
      var c = sal(r.role, 1) / P.payday * r.craft / wmi[producer[item]];
      r.ins.forEach(function (x) { c += x[1] * labor(x[0], memo); });
      memo[item] = c;
      return c;
    }

    function fill(post, must) {
      var site = typeof post !== "string";
      var role = site ? recipes[post].role : post;
      var reserve = P.reservePaydays * agg.payroll;
      var s1 = sal(role, 1);
      var net = netIncome();
      var exempt = !started[role];
      var H = P.horizon;
      var free, bc;
      if (site) { free = agg.cntA[post] < slots * B[post]; bc = bcost(post); }
      else if (post === "operator") { free = agg.operatorN < P.plantSlots * plants; bc = bcost(-1); }
      else { free = true; bc = 0; }
      var hireCpr = s1 * H + (free ? 0 : bc / slots);
      var cand = null;
      for (var i = 0; i < workers.length; i++) {
        var w = workers[i];
        if (w[0] === post && w[1] < maxL && (cand === null || w[1] < cand[1])) cand = w;
      }
      var promoCpr = null;
      if (cand !== null && P.promoEffect > 0) {
        var dsal0 = sal(role, cand[1] + 1) - sal(role, cand[1]);
        var fee0 = P.promoCost * sal(role, cand[1] + 1);
        promoCpr = (fee0 + dsal0 * H) / P.promoEffect;
      }
      function tryHire() {
        if (P.crewCap > 0 && workers.length >= P.crewCap) return false;
        if (net - s1 * (1 + P.hireMargin) < 0 && !exempt) return false;
        if (st.money < agg.payroll + s1) return false;
        seq += 1;
        workers.push([post, 1, seq, false]);
        started[role] = true;
        recompute();
        return true;
      }
      function tryPromote() {
        if (cand === null) return false;
        var dsal = sal(role, cand[1] + 1) - sal(role, cand[1]);
        var fee = P.promoCost * sal(role, cand[1] + 1);
        if (net - dsal * (1 + P.hireMargin) < 0) return false;
        if (st.money - fee < reserve + agg.payroll) return false;
        st.money -= fee;
        cand[1] += 1;
        recompute();
        return true;
      }
      function tryBuild() {
        if (site) {
          if (pending[post] > 0) return false;
          if (!must) {
            var va = valueAdd(post);
            var k = st.nextRes;
            var spare = st.money - bc - reserve - (k <= tgtK && resOk[k] ? resCost[k] : 0);
            var pb = va > 0 ? bc / (slots * va) : 1e18;
            if (pb > P.paybackMax * 60 * (spare >= 0 ? P.spareFactor : 1)) return false;
          }
        } else if (post === "operator") {
          if (plantsPending > 0) return false;
        } else return false;
        if (st.money - bc < reserve) return false;
        st.money -= bc;
        if (site) {
          pending[post] += 1;
          nbuilt[recipes[post].bld] += 1;
          queue.push([post, P.buildWork]);
        } else {
          plantsPending += 1;
          queue.push([-1, P.buildWork]);
        }
        return true;
      }
      if (promoCpr !== null && promoCpr < hireCpr) {
        if (tryPromote()) return true;
        return free ? tryHire() : false;
      }
      if (free) return tryHire() || tryPromote();
      return tryBuild() || tryPromote();
    }

    function plan() {
      var rsum = new Map(), rcnt = new Map();
      workers.forEach(function (w) {
        rsum.set(w[0], mget(rsum, w[0]) + wrate(w[1]));
        rcnt.set(w[0], mget(rcnt, w[0]) + 1);
      });
      function prate(q) { return rcnt.has(q) ? rsum.get(q) / rcnt.get(q) : 1; }
      var wr = prate("transporter");
      var dist = P.baseDistance + P.distPerBuilding * totalBuildings();
      var tPer = 2 * dist / (P.tCapacity * P.tSpeed * wr);
      var memo = {};
      function chain(x) {
        if (x in memo) return memo[x];
        if (supplyItems[x]) {   // one haul from the dock, and a loader unloads the truck
          memo[x] = [new Map([["loader", 1 / (P.loadRate * prate("loader"))]]), 0, 0];
          return memo[x];
        }
        var i = producer[x], r = recipes[i];
        var h = r.craft / (prate(i) * wmi[i]);
        var heads = new Map([[i, h]]);
        var moves = 0;
        var ev = r.power ? h / slots * drawOf(r.power) : 0;
        r.ins.forEach(function (inp) {
          var sub = chain(inp[0]), q = inp[1];
          sub[0].forEach(function (v, j) { heads.set(j, mget(heads, j) + q * v); });
          moves += q * (1 + sub[1]);
          ev += q * sub[2];
        });
        memo[x] = [heads, moves, ev];
        return memo[x];
      }
      function full(x, sell) {
        var c0 = chain(x);
        var heads = new Map(c0[0]), moves = c0[1] + 1, ev = c0[2];
        var coal = ev * P.coalUse / 100 / 60;
        if (coal > 0) {
          var cc = chain("coal");
          cc[0].forEach(function (v, j) { heads.set(j, mget(heads, j) + coal * v); });
          moves += coal * (1 + cc[1]);
        }
        heads.set("transporter", moves * tPer);
        if (ev > 0) heads.set("operator", ev / (P.evPerOperator * prate("operator")));
        if (sell) heads.set("loader", mget(heads, "loader") + 1 / (P.loadRate * prate("loader")));
        return heads;
      }
      function total(m) { var s = 0; m.forEach(function (v) { s += v; }); return s; }
      var tgt = new Map();
      var nb = totalBuildings();
      var upkeep = P.maintainRate > 0 ? nb * P.wearRate * 60 / (3600 * P.maintainRate * prate("builder")) : 0;
      var nbuild = Math.max(1, Math.ceil(upkeep * 1.2 + (queue.length ? 1 : 0) + (st.cond < 70 ? 1 : 0)));
      if (sphereOn()) nbuild += Math.ceil(P.stageBuildWork / (600 * prate("builder")));   // a stage up within about 10 min
      var left = P.crewCap - nbuild;
      var chainPosts = new Set();
      var k = st.nextRes;
      st.deliver = k <= tgtK && (st.lab >= 0 ||
        st.money >= P.goodsStartAt * resCost[k] + P.reservePaydays * agg.payroll);
      if (st.deliver && deliv[k] < goodsQty[k] - 1e-9) {
        var g = research[k].goods;
        if (unlocked[recipes[producer[g]].unlock]) {
          var h = full(g, false);
          var tot = total(h);
          var wait = st.lab >= 0 ? st.labLeft : 0;
          var site = -Infinity;
          h.forEach(function (v, j) { if (typeof j !== "string" && v > site) site = v; });
          var rate = Math.max((goodsQty[k] - deliv[k]) / Math.max(300, 0.7 * wait), 1 / site);
          rate = Math.min(rate, 0.6 * left / tot);
          h.forEach(function (v, j) {
            tgt.set(j, mget(tgt, j) + v * rate);
            if (typeof j !== "string") chainPosts.add(j);
          });
          left -= rate * tot;
        }
      }
      if (sphereOn() && left > 0) {
        // the megastructure: every remaining stage's parts together, so each stage's parts arrive in step
        var bundle = new Map(), btot = 0;
        sphereNeed().forEach(function (q, x) {
          if (q <= 1e-9) return;
          var hh = full(x, false);
          hh.forEach(function (v, j) { bundle.set(j, mget(bundle, j) + q * v); });
          btot += q * total(hh);
        });
        if (btot > 0) {
          var srate = P.sphereShare * left / btot;
          bundle.forEach(function (v, j) {
            tgt.set(j, mget(tgt, j) + v * srate);
            if (typeof j !== "string") chainPosts.add(j);
          });
          left -= srate * btot;
        }
      }
      var best = null, bv = 0;
      itemIds.forEach(function (x) {
        if (supplyItems[x] || !unlocked[recipes[producer[x]].unlock]) return;
        var v = price[x] * prem[x] / total(full(x, true));
        if (v > bv) { best = x; bv = v; }
      });
      st.bv = bv;
      var sold = 0;
      if (best !== null && left > 0) {
        var hb = full(best, true);
        sold = left / total(hb);
        hb.forEach(function (v, j) { tgt.set(j, mget(tgt, j) + v * sold); });
      }
      var bays2 = sold * P.truckTurnaround / P.orderSize;
      tgt.set("loader", Math.max(mget(tgt, "loader"), (bays2 - 1) * P.loadersPerBay));
      st.prio = chainPosts;
      var out = new Map();
      tgt.forEach(function (v, j) {
        var n = pyRound(v);
        if (n === 0 && v > 1e-6) n = 1;   // a chain needs every post it uses, however small
        if (n > 0) out.set(j, n);
      });
      out.set("builder", nbuild);
      // rounding overshoot: trim the sold chain's biggest post, never builders or the goods chain
      while (total(out) > P.crewCap) {
        var jm = null;
        out.forEach(function (n, q) {
          if (q === "builder" || chainPosts.has(q) || n <= 1) return;
          if (jm === null || n > out.get(jm) || (n === out.get(jm) && String(q) > String(jm))) jm = q;
        });
        if (jm === null) break;
        out.set(jm, out.get(jm) - 1);
      }
      return [out, best];
    }

    function planDecide() {
      var pl = plan();
      planT = new Map();
      pl[0].forEach(function (n, q) { if (n > 0) planT.set(q, n); });
      st.best = pl[1];
      var reserve = P.reservePaydays * agg.payroll;
      var k = st.nextRes;
      var save = k <= tgtK && resOk[k] && st.lab < 0 ? resCost[k] : 0;
      var netS = Math.max(netIncome(), 1) / P.payday;
      var waitS = Math.max(0, save + reserve - st.money) / netS;
      var bv = st.bv;
      function canSpend(x, gainS) {
        if (st.money - x < reserve + agg.payroll) return false;
        if (st.money - x >= save + reserve) return true;
        return gainS > 0 && x / gainS < waitS;
      }
      function counts() {
        var c = new Map();
        workers.forEach(function (w) { c.set(w[0], mget(c, w[0]) + 1); });
        return c;
      }
      function room(q, c) {
        if (typeof q === "string") return q !== "operator" || mget(c, q) < P.plantSlots * plants;
        return mget(c, q) < slots * B[q];
      }
      // a. buildings and plants the plan needs (one per post per decision)
      var keys = Array.from(planT.keys()).sort(function (a, b) {
        var sa = String(a), sb = String(b);
        return sa < sb ? -1 : sa > sb ? 1 : 0;
      });
      keys.forEach(function (q) {
        var n = planT.get(q), bc;
        if (typeof q !== "string") {
          if (n > slots * (B[q] + pending[q]) && pending[q] === 0) {
            bc = bcost(q);
            if (canSpend(bc, slots * bv)) {
              st.money -= bc;
              pending[q] += 1;
              nbuilt[recipes[q].bld] += 1;
              queue.push([q, P.buildWork]);
            }
          }
        } else if (q === "operator" && n > P.plantSlots * (plants + plantsPending) && plantsPending === 0) {
          bc = bcost(-1);
          if (canSpend(bc, P.plantSlots * bv)) {
            st.money -= bc;
            plantsPending += 1;
            queue.push([-1, P.buildWork]);
          }
        }
      });
      // b. retrain surplus onto deficits (free, keeps the level); c. hire for the rest
      var broke = false, it, c;
      for (it = 0; it < Math.trunc(P.crewCap); it++) {
        c = counts();
        var defs = [];
        planT.forEach(function (n, q) { if (mget(c, q) < n && room(q, c)) defs.push([1 - mget(c, q) / n, q]); });
        if (!defs.length) { broke = true; break; }
        defs.sort(function (a, b) {
          if (a[0] !== b[0]) return b[0] - a[0];
          var ia = typeof a[1] === "string" ? 1 : 0, ib = typeof b[1] === "string" ? 1 : 0;   // sites first on a tie
          if (ia !== ib) return ia - ib;
          var sa = String(a[1]), sb = String(b[1]);
          return sa < sb ? -1 : sa > sb ? 1 : 0;
        });
        var q = defs[0][1];
        var v = null;
        // C10b fix (a sim player weakness, not a game rule): never retrain one of the last two miners onto a support post (crew_sim.py)
        var nMiners = 0;
        workers.forEach(function (x) { if (typeof x[0] !== "string") nMiners++; });
        var keepMiners = typeof q === "string" && nMiners <= 2;
        for (var wi = 0; wi < workers.length; wi++) {
          var w = workers[wi];
          if (keepMiners && typeof w[0] !== "string") continue;
          if (w[0] !== q && mget(c, w[0]) > mget(planT, w[0]) &&
              (v === null || w[1] < v[1] || (w[1] === v[1] && w[2] < v[2]))) v = w;
        }
        if (v !== null) { v[0] = q; recompute(); continue; }
        var role = roleOf(q), s1 = sal(role, 1);
        // promoting someone on this post is cheaper per unit of work than a new hire: promote instead
        var cand = null;
        workers.forEach(function (w2) { if (w2[0] === q && w2[1] < maxL && (cand === null || w2[1] < cand[1])) cand = w2; });
        if (cand !== null && P.promoEffect > 0) {
          var dsal = sal(role, cand[1] + 1) - sal(role, cand[1]);
          var fee = P.promoCost * sal(role, cand[1] + 1);
          if ((fee + dsal * P.horizon) / P.promoEffect < s1 * P.horizon || workers.length >= P.crewCap) {
            if (netIncome() - dsal * (1 + P.hireMargin) >= 0 &&
                canSpend(fee, P.promoEffect * bv - dsal / P.payday)) {
              st.money -= fee;
              cand[1] += 1;
              recompute();
            }
            return;
          }
        }
        if (workers.length >= P.crewCap) { broke = true; break; }
        var rich = st.money >= P.horizon * agg.payroll;
        if (!(rich || netIncome() - s1 >= 0 || !started[role])) { broke = true; break; }
        if (st.money < agg.payroll + s1 + reserve) { broke = true; break; }
        seq += 1;
        workers.push([q, 1, seq, false]);
        started[role] = true;
        recompute();
      }
      if (!broke) return;
      // d. promote when the plan is staffed: the lowest level on the biggest post (it frees heads to sell more)
      c = counts();
      var short = false;
      planT.forEach(function (n, q2) { if (mget(c, q2) < n) short = true; });
      if (short && workers.length < P.crewCap) return;
      var cd = null;
      workers.forEach(function (w3) {
        if (w3[1] >= maxL) return;
        if (cd === null) { cd = w3; return; }
        var a0 = mget(planT, w3[0]), b0 = mget(planT, cd[0]);
        if (a0 > b0 || (a0 === b0 && -w3[1] > -cd[1])) cd = w3;
      });
      if (cd === null) return;
      var role2 = roleOf(cd[0]);
      var dsal2 = sal(role2, cd[1] + 1) - sal(role2, cd[1]);
      var fee2 = P.promoCost * sal(role2, cd[1] + 1);
      if (netIncome() - dsal2 * (1 + P.hireMargin) < 0 || !canSpend(fee2, P.promoEffect * bv - dsal2 / P.payday)) return;
      st.money -= fee2;
      cd[1] += 1;
      recompute();
    }

    function decide() {
      var k = st.nextRes;
      if (st.lab < 0 && k <= tgtK && resOk[k] && deliv[k] >= goodsQty[k] - 1e-9) {
        if (st.money >= resCost[k] + P.reservePaydays * agg.payroll) {
          st.money -= resCost[k];
          st.lab = k;
          st.labLeft = resTimer[k];
          st.nextRes = k + 1;
          resStart[research[k].id] = st.t;
          return;
        }
      }
      if (P.planner >= 0.5 && P.crewCap > 0) { planDecide(); return; }
      var prod = {}, cons = {};
      itemIds.forEach(function (x) { prod[x] = 0; cons[x] = 0; });
      var drawN = 0, i, r;
      for (i = 0; i < nR; i++) {
        r = recipes[i];
        if (agg.rateA[i] <= 0) continue;
        var c = agg.rateA[i] * wmi[i] / r.craft;
        prod[r.out] += c;
        for (var j = 0; j < r.ins.length; j++) cons[r.ins[j][0]] += c * r.ins[j][1];
        if (r.power) drawN += Math.min(B[i], agg.cntA[i] / slots) * drawOf(r.power);
      }
      var supN = agg.operatorA * P.evPerOperator;
      cons.coal += drawN * P.coalUse / 100 / 60;
      var sold = 0, carry = 0;
      itemIds.forEach(function (x) { sold += Math.max(0, prod[x] - cons[x]); carry += cons[x]; });
      carry += sold;
      var dist = P.baseDistance + P.distPerBuilding * totalBuildings();
      var tcap = agg.transporterA * P.tCapacity * P.tSpeed / (2 * dist);
      var nL = agg.loaderN, thr = 0;
      if (nL > 0) {
        var nb = 1 + Math.floor(nL / P.loadersPerBay);
        thr = Math.min(agg.loaderA * P.loadRate, nb * P.orderSize / P.truckTurnaround);
      }
      var nbld = totalBuildings();
      var need = [];
      if (drawN > supN) need.push("operator");
      if ((agg.builderN === 0 && (nbld > 0 || queue.length)) ||
          agg.builderA * P.maintainRate / 60 < nbld * P.wearRate / 3600 || st.cond < 70) need.push("builder");
      if (sold > 0 && thr < sold) need.push("loader");
      if (carry > 0 && tcap < carry) need.push("transporter");
      var worst = -1, wr = 0.95;
      for (i = 0; i < nR; i++) {
        r = recipes[i];
        if (!unlocked[r.unlock]) continue;
        var o = r.out;
        if (cons[o] > 0 && prod[o] / cons[o] < wr) { worst = i; wr = prod[o] / cons[o]; }
      }
      if (worst >= 0) need.push(worst);
      var best = -1, br = 0, memo = {};
      for (i = 0; i < nR; i++) {
        r = recipes[i];
        if (!unlocked[r.unlock] || r.depth < st.minDepth) continue;
        var ratio = price[r.out] * prem[r.out] / labor(r.out, memo);
        if (ratio > br) { best = i; br = ratio; }
      }
      for (i = 0; i < need.length; i++) if (fill(need[i], true)) return;
      if (best >= 0 && worst < 0) fill(best, false);
    }

    var dt = 1, maxT = P.maxHours * 3600;
    var prestigeT = null, threshT = null, targetT = null;
    var thresholdMoney = T.thresholdNW / P.prestigeConv;
    var nextDecision = 0;
    function finish(i) {
      if (i < 0) { plants += 1; plantsPending -= 1; } else { B[i] += 1; pending[i] -= 1; }
      queue.shift();
    }
    while (st.t < maxT) {
      if (st.t >= nextDecision - 1e-9) { decide(); nextDecision += P.decisionInterval; }
      st.t += dt;
      if (st.lab >= 0) {
        st.labLeft -= dt;
        if (st.labLeft <= 0) {
          var rid = research[st.lab].id;
          unlocked[rid] = true;
          resTime[rid] = st.t;
          st.lab = -1;
          reprice();
        }
      }
      var bwork = agg.builderW * dt;
      while (queue.length && bwork > 0) {
        var w = Math.min(bwork, queue[0][1]);
        queue[0][1] -= w;
        bwork -= w;
        if (queue[0][1] <= 1e-9) finish(queue[0][0]);
      }
      while (queue.length && queue[0][1] <= 1e-9) finish(queue[0][0]);
      // megastructure: once a stage's parts are all on site, builders put it up (after construction, before upkeep)
      if (sphereOn() && stageReady() && (bwork > 0 || st.sWork <= 1e-9)) {
        var ws = Math.min(bwork, st.sWork);
        st.sWork -= ws;
        bwork -= ws;
        if (st.sWork <= 1e-9) {
          var stg = stages[st.stage];
          if (stg.reward === "OutputMultiplier") msEff.out += stg.value;
          else if (stg.reward === "SpeedMultiplier") msEff.speed += stg.value;
          else msEff.prestige += stg.value;
          stageT.push(st.t);
          st.stage += 1;
          st.sWork = +P.stageBuildWork;
          sdel = {};
          setWm();
        }
      }
      var nbld = totalBuildings();
      if (nbld > 0) {
        st.cond += bwork * P.maintainRate / 60 / nbld - P.wearRate / 3600 * dt;
        st.cond = Math.min(100, Math.max(0, st.cond));
      }
      var condF = st.cond >= 50 ? 1 : st.cond / 50;
      var dist = P.baseDistance + P.distPerBuilding * nbld;
      var Tb = agg.transporterW * P.tCapacity * P.tSpeed / (2 * dist) * dt;
      var draw = 0, i, r;
      for (i = 0; i < nR; i++) {
        r = recipes[i];
        if (r.power && agg.cntW[i] > 0)
          draw += Math.min(B[i], agg.cntW[i] / slots) * drawOf(r.power);
      }
      var supply = agg.operatorW * P.evPerOperator * condF;
      var needp = Math.min(draw, supply);
      var coalNeed = needp * P.coalUse / 100 / 60 * dt;
      var supplied;
      if (coalNeed > 0) {
        var got = Math.min(coalNeed, stock.coal, Tb);
        stock.coal -= got;
        Tb -= got;
        supplied = needp * got / coalNeed;
      } else supplied = P.coalUse <= 0 ? needp : 0;
      var pr = draw > 0 ? Math.min(1, supplied / draw) : 1;
      st.power = pr;
      if (pr < 0.95) diag.powerS += 1;
      // finished goods move first (job board priority): research deliveries, then the dock
      var kd = st.nextRes;
      if (st.deliver && kd < research.length && deliv[kd] < goodsQty[kd] - 1e-9) {
        var gd = research[kd].goods;
        var xd = Math.min(goodsQty[kd] - deliv[kd], stock[gd], Tb);
        if (xd > 0) {
          stock[gd] -= xd;
          Tb -= xd;
          deliv[kd] += xd;
          if (deliv[kd] >= goodsQty[kd] - 1e-9) delivT[research[kd].id] = st.t;
        }
      }
      // megastructure: haul the current stage's parts to the site (after lab goods, before the dock)
      if (sphereOn() && !stageReady()) {
        var scs = stages[st.stage].costs;
        for (var si = 0; si < scs.length; si++) {
          var sit = scs[si][0], sq = scs[si][1], sgot = sdel[sit] || 0;
          var sx = Math.min(sq - sgot, stock[sit], Tb);
          if (sx > 0) { stock[sit] -= sx; Tb -= sx; sdel[sit] = sgot + sx; }
        }
      }
      // supply truck: the Biology stock's ecosystems arrive by truck and loaders unload them like any truck
      var capL = agg.loaderW * P.loadRate * dt;
      if (sup[0] > 0) {
        sup[0] -= dt;
        if (sup[0] <= 0) sup[1] += P.supplyBatch;
      }
      var used = Math.min(sup[1], capL);
      if (used > 0) { sup[1] -= used; stock.ecosystem += used; }
      if (sup[0] <= 0 && unlocked.dyson_engineering === true && stock.ecosystem + sup[1] <= P.supplyBatch / 2) {
        var scost = P.supplyBatch * P.supplyPrice * price.ecosystem;
        if (st.money >= scost + agg.payroll) {
          st.money -= scost;
          sup[0] = P.supplyTrip;
          supStat[0] += 1;
          supStat[1] += scost;
        }
      }
      var nL = agg.loaderN;
      var nb = nL > 0 ? 1 + Math.floor(nL / P.loadersPerBay) : 0;
      while (bays.length < nb) bays.push([0, 0, 0]);
      var loading = 0, bi;
      for (bi = 0; bi < nb; bi++) if (bays[bi][2] <= 0) loading++;
      var perb = loading > 0 ? (capL - used) / loading : 0;
      var keep = {};
      itemIds.forEach(function (x) { keep[x] = 0; });
      for (i = 0; i < nR; i++) {
        if (agg.cntA[i] > 0 && unlocked[recipes[i].unlock])
          recipes[i].ins.forEach(function (x) { keep[x[0]] = P.bufferUnits; });
      }
      if (agg.operatorN > 0 && P.coalUse > 0) keep.coal = P.bufferUnits;   // the generator's fuel is not for sale
      if (sphereOn()) {                                                    // megastructure parts are not for sale
        sphereNeed().forEach(function (q, x) { if (q > keep[x]) keep[x] = q; });
      }
      // while the sphere goes up the trucks take only the product the plan sells (no spill of surplus intermediates)
      var sellOnly = sphereOn() ? st.best : false;
      for (bi = 0; bi < nb; bi++) {
        var b = bays[bi];
        if (b[2] > 0) { b[2] -= dt; continue; }
        var room = Math.min(perb, P.orderSize - b[0]);
        for (var oi = 0; oi < orderItems.length; oi++) {
          var k2 = orderItems[oi];
          if (room <= 1e-12 || Tb <= 1e-12) break;
          if (sellOnly !== false && k2 !== sellOnly) continue;
          var avail = stock[k2] - keep[k2];
          if (avail <= 0) continue;
          var x = Math.min(room, avail, Tb);
          stock[k2] -= x;
          Tb -= x;
          room -= x;
          b[0] += x;
          b[1] += x * price[k2] * prem[k2];
        }
        if (b[0] >= P.orderSize - 1e-9) {
          st.money += b[1];
          st.life += b[1];
          st.rev += b[1];
          b[0] = 0; b[1] = 0; b[2] = P.truckTurnaround;
        }
      }
      var sneed = sphereOn() ? sphereNeed() : null;
      // stations, deepest first; the research goods chain before the rest
      var order = proc;
      if (st.prio && st.prio.size) {
        var pset = st.prio;
        order = proc.slice().sort(function (a, b) { return (pset.has(a) ? 0 : 1) - (pset.has(b) ? 0 : 1); });
      }
      for (var pk = 0; pk < nR; pk++) {
        i = order[pk];
        r = recipes[i];
        if (!unlocked[r.unlock] || agg.rateW[i] <= 0) continue;
        var c = agg.rateW[i] * wmi[i] / r.craft * condF * (r.power ? pr : 1) * dt;
        if (sphereOn()) {   // demand-driven while the sphere goes up: a full output buffer stops the building
          var rm = P.outCap + (sneed.has(r.out) ? sneed.get(r.out) : 0) - stock[r.out];
          if (rm <= 0) continue;
          c = Math.min(c, rm);
        }
        var per = 0, j;
        for (j = 0; j < r.ins.length; j++) { c = Math.min(c, stock[r.ins[j][0]] / r.ins[j][1]); per += r.ins[j][1]; }
        if (per > 0 && c * per > Tb) c = Tb / per;
        if (c <= 0) continue;
        for (j = 0; j < r.ins.length; j++) stock[r.ins[j][0]] -= c * r.ins[j][1];
        Tb -= c * per;
        stock[r.out] += c;
      }
      if (Tb <= 1e-9) diag.haulS += 1;
      if (unlocked.dyson_engineering === true && agg.rateW[producer.dyson_node] > 0 && stock.ecosystem < 1) diag.ecoS += 1;
      if (agg.payroll > 0 && st.money < P.tapBelowPaydays * agg.payroll) {
        var v = P.tapRate / 60 * dt * P.veinPrice * tapValue;
        st.money += v; st.life += v; st.rev += v;
      }
      st.payT += dt;
      if (st.payT >= P.payday - 1e-9) {
        st.payT -= P.payday;
        var due = agg.payroll;
        for (i = 0; i < workers.length; i++) workers[i][3] = false;
        var nStrike = 0;
        if (st.money < due) {
          for (i = workers.length - 1; i >= 0; i--) {
            if (due <= st.money) break;
            due -= sal(roleOf(workers[i][0]), workers[i][1]);
            workers[i][3] = true;
            nStrike++;
          }
        }
        st.money -= due;
        recompute();
        hist.push(st.rev);
        if (hist.length > P.incomeWindow) hist.shift();
        if (nStrike) strikes.push([Math.round(st.t), nStrike]);
        if (series) {
          var crew = {};
          ROLES.forEach(function (x) { crew[x] = 0; });
          var lvls = 0;
          workers.forEach(function (w2) { crew[roleOf(w2[0])] += 1; lvls += w2[1]; });
          outSeries.push([st.t / 60, st.money, netIncome(), st.rev, agg.payroll]
            .concat(ROLES.map(function (x) { return crew[x]; }))
            .concat([nStrike, st.life, st.cond, pr, workers.length ? lvls / workers.length : 0]));
        }
        st.rev = 0;
      }
      if (targetT === null && resTime[tgtId] !== undefined) targetT = resTime[tgtId];
      if (threshT === null && st.life >= thresholdMoney) threshT = st.t;
      if (prestigeT === null && targetT !== null && threshT !== null) {
        prestigeT = st.t;
        if (!mega) break;
      }
      if (mega && st.stage >= nstage) break;
    }
    var crewF = {};
    ROLES.forEach(function (x) { crewF[x] = 0; });
    var lv2 = 0;
    workers.forEach(function (w3) { crewF[roleOf(w3[0])] += 1; lv2 += w3[1]; });
    var nw = T.nwOther + st.life * P.prestigeConv;
    var gain = 1 + msEff.prestige;       // Stellar Engine: prestige gain +1.0
    function stars(x) {
      return x >= T.pBase * T.pWall ? Math.trunc(Math.trunc(Math.log10(x / T.pBase) * T.pScale) * (1 + 0.05 * T.echo) * gain) : 0;
    }
    var hours = (prestigeT || st.t) / 3600;
    var met = stars(nw) - stars(T.nwOther);
    var rh = {};
    Object.keys(resTime).forEach(function (k3) { rh[k3] = resTime[k3] / 3600; });
    var rsh = {};
    Object.keys(resStart).forEach(function (k6) { rsh[k6] = resStart[k6] / 3600; });
    var stageH = [];
    for (var sg = 0; sg < nstage; sg++) stageH.push(sg < stageT.length ? stageT[sg] / 3600 : null);
    var goods = {}, dh = {};
    research.forEach(function (r, k4) {
      if (goodsQty[k4] > 0) goods[r.id] = [goodsQty[k4], r.goods, Math.round(deliv[k4] * 10) / 10];
    });
    Object.keys(delivT).forEach(function (k5) { dh[k5] = delivT[k5] / 3600; });
    var blds = {};
    for (var bi2 = 0; bi2 < nR; bi2++) if (B[bi2]) blds[recipes[bi2].id] = B[bi2];
    var swp = 0;
    strikes.forEach(function (s) { swp += s[1]; });
    return {
      prestige_h: prestigeT ? prestigeT / 3600 : null, threshold_h: threshT ? threshT / 3600 : null,
      target_h: targetT ? targetT / 3600 : null, threshold_money: thresholdMoney, research_h: rh,
      research_start_h: rsh,
      stage_h: stageH, mega_h: stageT.length >= nstage ? stageT[nstage - 1] / 3600 : null,
      diag: { haul_s: diag.haulS, power_s: diag.powerS, eco_s: diag.ecoS, supply_trips: supStat[0], supply_spent: supStat[1] },
      ms_eff: msEff,
      goods: goods, delivered_h: dh,
      crew: crewF, crew_total: workers.length, avg_level: workers.length ? lv2 / workers.length : 0,
      buildings: blds, plants: plants, payroll: agg.payroll, lifetime: st.life, money: st.money,
      strikes: strikes, strike_paydays: strikes.length, strike_worker_paydays: swp,
      stars: stars(nw), met_stars: met, stars_per_h: hours ? met / hours : 0, series: outSeries
    };
  }
  return { simulate: simulate, ROLES: ROLES, RESEARCH_ORDER: RESEARCH_ORDER };
})();
if (typeof module !== "undefined") module.exports = CrewSim;
