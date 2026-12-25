using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UIElements;

namespace MobileIdleBuilder
{
    /// <summary>
    /// The Season panel's list (version 1, free track): a header with the tier and time left, today's tasks, the
    /// week chapters, the season-long tasks, then the 20-tier track with claim buttons. Built in code with the
    /// achievement card styles; <see cref="SeasonPanelSubController"/> owns the panel. <see cref="Build"/> returns
    /// the in-place updates (progress bars, counts, countdowns) the controller runs while the panel is open, so
    /// progress moves live without rebuilding the list (owner, 2026-12-23: it only changed after reopening).
    /// </summary>
    public static class SeasonPanelView
    {
        public static List<Action> Build(VisualElement list, SeasonService svc, Action redraw)
        {
            var live = new List<Action>();
            if (svc == null || svc.Definition == null)
            {
                list.Add(Message(Loc.Ui("No season is running right now.")));
                return live;
            }
            svc.Prepare();
            var def   = svc.Definition;
            var state = svc.State;
            if (!svc.IsLive)
            {
                var msg = Message("");
                void Waiting()
                {
                    msg.text = svc.TryStart(out var start) && GameClock.UtcNow < start
                        ? Loc.Ui("{0} starts in {1}.", Loc.Data(def.name), Countdown(start - GameClock.UtcNow))
                        : Loc.Ui("{0} has ended. A new season starts soon.", Loc.Data(def.name));
                }
                Waiting();
                list.Add(msg);
                live.Add(Waiting);
                return live;
            }

            list.Add(Header(svc, def, state, live));

            var today = Section(Loc.Ui("Today's tasks"), "");
            var todayNote = today.Q<Label>(className: "season-section__note");
            live.Add(() => todayNote.text = Loc.Ui("New tasks in {0}", Countdown(svc.TimeToNextDay)));
            list.Add(today);
            foreach (var task in svc.TodaysDailies)
                list.Add(TaskCard(task, SeasonRules.DailyPrefix + task.id, state, live));

            int week = svc.Week;
            for (int w = 1; w <= 2; w++)
            {
                var tasks = TasksOfWeek(def, w);
                if (tasks.Count == 0) continue;
                if (w > week)
                {
                    list.Add(Section(Loc.Ui("Week {0}", w), Loc.Ui("Opens on day {0}", (w - 1) * 7 + 1)));
                    continue;
                }
                list.Add(Section(Loc.Ui("Week {0}", w), w < week ? Loc.Ui("Still open until the season ends") : ""));
                foreach (var task in tasks) list.Add(TaskCard(task, task.id, state, live));
            }

            var seasonLong = TasksOfWeek(def, 0);
            if (seasonLong.Count > 0)
            {
                list.Add(Section(Loc.Ui("All season"), ""));
                foreach (var task in seasonLong) list.Add(TaskCard(task, task.id, state, live));
            }

            list.Add(Section(Loc.Ui("Reward track"), Loc.Ui("{0} points a tier", def.tierPoints)));
            int reached = SeasonRules.TierReached(def, state.points);
            for (int tier = 1; tier <= SeasonRules.TierCount(def); tier++)
                list.Add(TierCard(svc, def, state, tier, reached, redraw));
            return live;
        }

        static List<SeasonTask> TasksOfWeek(SeasonDefinition def, int week)
        {
            var result = new List<SeasonTask>();
            if (def.tasks != null)
                foreach (var t in def.tasks) if (t != null && Math.Max(0, t.week) == week) result.Add(t);
            return result;
        }

        static VisualElement Header(SeasonService svc, SeasonDefinition def, SeasonSaveData state, List<Action> live)
        {
            var card = new VisualElement();
            card.AddToClassList("ach-card");
            card.AddToClassList("season-header");

            var name = new Label(Loc.Data(def.name));
            name.AddToClassList("season-header__name");
            card.Add(name);

            int reached = SeasonRules.TierReached(def, state.points);
            int tiers   = SeasonRules.TierCount(def);
            var line = new Label(Loc.Ui("Tier {0} of {1}   ·   {2} points", reached, tiers, state.points));
            line.AddToClassList("ach-card-stage");
            card.Add(line);

            int toNext = SeasonRules.PointsToNext(def, state.points);
            float ratio = toNext == 0 ? 1f : 1f - (float)toNext / def.tierPoints;
            card.Add(Bar(ratio, out _));

            var info = new Label();
            info.AddToClassList("ach-card-desc");
            void Info()
            {
                info.text = toNext > 0
                    ? Loc.Ui("{0} points to tier {1}   ·   week {2}, {3} left", toNext, reached + 1, svc.Week, Countdown(svc.TimeLeft))
                    : Loc.Ui("Track complete!   ·   {0} left", Countdown(svc.TimeLeft));
            }
            Info();
            live.Add(Info);
            card.Add(info);
            return card;
        }

        static VisualElement TaskCard(SeasonTask task, string key, SeasonSaveData state, List<Action> live)
        {
            int stagesDone = (int)SeasonRules.Get(state.stagesDone, key);
            var targets    = SeasonServerRules.StagesFor(task, state.band);
            int stageCount = targets.Length;
            bool complete  = stagesDone >= stageCount;
            int shown      = Math.Min(stagesDone, Math.Max(0, stageCount - 1));
            long target    = stageCount > 0 ? targets[shown] : 0;
            int points     = task.points != null && shown < task.points.Length ? task.points[shown] : 0;

            var card = new VisualElement();
            card.AddToClassList("ach-card");
            if (complete) card.AddToClassList("ach-card--completed");

            var row = new VisualElement();
            row.AddToClassList("ach-card-row");
            var check = new Label(complete ? "" : "○");
            check.AddToClassList("ach-card-check");
            if (complete) { GlyphIcon.SetOn(check, GlyphIcon.Kind.Check); check.AddToClassList("ach-card-check--done"); }
            row.Add(check);

            var body = new VisualElement();
            body.AddToClassList("ach-card-body");
            var name = new Label(Loc.Format(Loc.Data(task.text), target.ToString("N0")));
            name.AddToClassList("ach-card-name");
            body.Add(name);
            if (stageCount > 1)
            {
                var stage = new Label(Loc.Ui("Stage {0} of {1}", shown + 1, stageCount));
                stage.AddToClassList("ach-card-stage");
                body.Add(stage);
            }
            var reward = new Label(complete ? Loc.Ui("Done") : Loc.Ui("+{0} points", points));
            reward.AddToClassList("ach-card-reward");
            body.Add(reward);
            row.Add(body);
            card.Add(row);

            if (!complete && target > 1)
            {
                card.Add(Bar(0f, out var fill));
                var count = new Label();
                count.AddToClassList("ach-card-desc");
                card.Add(count);
                // Live: the count and bar follow the saved progress while the panel is open.
                void Progress()
                {
                    long progress = Math.Min(SeasonRules.Get(state.progress, key), target);
                    fill.style.width = new StyleLength(new Length(Mathf.Clamp01((float)((double)progress / target)) * 100f, LengthUnit.Percent));
                    count.text = $"{progress:N0} / {target:N0}";
                }
                Progress();
                live.Add(Progress);
            }
            return card;
        }

        static VisualElement TierCard(SeasonService svc, SeasonDefinition def, SeasonSaveData state, int tier, int reached, Action redraw)
        {
            var t = SeasonRules.TierAt(def, tier);
            bool claimed   = state.claimed.Contains(tier);
            bool claiming  = svc.IsClaiming(tier);
            bool claimable = !claiming && SeasonRules.CanClaim(def, state, tier);
            bool empty     = t?.free == null || t.free.IsEmpty;

            var card = new VisualElement();
            card.AddToClassList("ach-card");
            card.AddToClassList("season-tier");
            if (claimable)                                  card.AddToClassList("ach-card--claimable");
            else if (claimed || (tier <= reached && empty)) card.AddToClassList("ach-card--completed");
            else if (tier > reached)                        card.AddToClassList("season-tier--locked");

            var row = new VisualElement();
            row.AddToClassList("ach-card-row");
            var number = new Label(tier.ToString());
            number.AddToClassList("season-tier__number");
            row.Add(number);

            var body = new VisualElement();
            body.AddToClassList("ach-card-body");
            var reward = new Label(empty ? Loc.Ui("No free reward") : RewardText(t.free));
            reward.AddToClassList("ach-card-name");
            body.Add(reward);
            var status = new Label(claiming  ? Loc.Ui("Claiming...")
                                 : claimed   ? Loc.Ui("Claimed")
                                 : claimable ? Loc.Ui("Ready to claim")
                                 : tier <= reached ? ""
                                 : Loc.Ui("{0} points", tier * def.tierPoints));
            status.AddToClassList("ach-card-desc");
            body.Add(status);
            row.Add(body);

            if (claimable)
            {
                var btn = new Button { text = Loc.Ui("Claim") };
                btn.AddToClassList("ach-claim-btn");
                int captured = tier;
                btn.clicked += () => { svc.Claim(captured); redraw?.Invoke(); };
                row.Add(btn);
            }
            card.Add(row);
            return card;
        }

        /// <summary>"♦ 25   ◈ 1.2M   ✦ 10": what a reward pays now (entropy priced from current production).</summary>
        public static string RewardText(SeasonReward r)
        {
            var parts = new List<string>();
            if (r.crystals > 0) parts.Add($"♦ {r.crystals}");
            if (r.entropyMinutes > 0)
            {
                long now = SeasonService.EntropyFor(r, SaveManager.Instance?.Current);
                parts.Add(now > 0 ? NumberFormat.Entropy(now)
                        : r.entropyMinutes % 60 == 0 ? Loc.Ui("{0}h of production", r.entropyMinutes / 60)
                        : Loc.Ui("{0} min of production", r.entropyMinutes));
            }
            if (r.prestigeCurrency > 0) parts.Add($"✦ {r.prestigeCurrency}");
            return string.Join("   ", parts);
        }

        static VisualElement Section(string title, string note)
        {
            var row = new VisualElement();
            row.AddToClassList("season-section");
            var t = new Label(title);
            t.AddToClassList("season-section__title");
            row.Add(t);
            var n = new Label(note);
            n.AddToClassList("season-section__note");
            row.Add(n);
            return row;
        }

        static Label Message(string text)
        {
            var l = new Label(text);
            l.AddToClassList("ach-locked-msg");
            return l;
        }

        static VisualElement Bar(float ratio, out VisualElement fill)
        {
            var bar = new VisualElement();
            bar.AddToClassList("ach-progress-bar");
            fill = new VisualElement();
            fill.AddToClassList("ach-progress-fill");
            fill.style.width = new StyleLength(new Length(Mathf.Clamp01(ratio) * 100f, LengthUnit.Percent));
            bar.Add(fill);
            return bar;
        }

        /// <summary>"3d 4h", "5h 12m" or "8m".</summary>
        public static string Countdown(TimeSpan span)
        {
            if (span < TimeSpan.Zero) span = TimeSpan.Zero;
            if (span.TotalDays >= 1)  return Loc.Ui("{0}d {1}h", (int)span.TotalDays, span.Hours);
            if (span.TotalHours >= 1) return Loc.Ui("{0}h {1}m", (int)span.TotalHours, span.Minutes);
            return Loc.Ui("{0}m", Math.Max(1, span.Minutes));
        }
    }
}
