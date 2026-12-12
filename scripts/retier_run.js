// node scripts/retier_run.js <data.json> <jobs.json>  ->  JSON array of Retier.run results, one per job.
// A job is { levers: L, opts: { useCrew, fixedPlan } }. Used by scripts/retier_sim.py.
const fs = require("fs");
const Retier = require("./retier_engine.js");
const D = JSON.parse(fs.readFileSync(process.argv[2], "utf8"));
const jobs = JSON.parse(fs.readFileSync(process.argv[3], "utf8"));
const out = jobs.map(j => Retier.run(D, j.levers || {}, j.opts || {}));
process.stdout.write(JSON.stringify(out));
