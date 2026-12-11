// node check_parity.js cases.json -> JSON results of the JS engine for each case ({P, target}).
const fs = require("fs");
const path = require("path");
const CrewSim = require("./crew_sim_engine.js");
const doc = JSON.parse(fs.readFileSync(path.join(__dirname, "baseline.json"), "utf8"));
const cases = JSON.parse(fs.readFileSync(process.argv[2], "utf8"));
const out = cases.map(c => {
  const T = Object.assign({}, doc.today[c.target], { target: c.target });
  const r = CrewSim.simulate(c.P, doc.data, T, false);
  return { prestige_h: r.prestige_h, threshold_h: r.threshold_h, target_h: r.target_h, crew_total: r.crew_total,
           lifetime: r.lifetime, strike_paydays: r.strike_paydays, met_stars: r.met_stars,
           mega_h: r.mega_h, stage_h: r.stage_h, stars: r.stars };
});
process.stdout.write(JSON.stringify(out));
