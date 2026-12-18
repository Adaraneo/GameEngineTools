// Services/EnergyByActionTally.cs — attributes the kcal spent between two PHYSIO snapshots to the plan the previous BEHAV snapshot showed.
using System.Text.Json.Nodes;
using LogReader.Parsing;

namespace LogReader.Services;

public sealed class EnergyByActionTally
{
    private readonly List<JsonObject> _rows;
    private Dictionary<(string Day, string Action), JsonObject>? _index;
    private string _plan = "";
    private double? _lastSpent, _lastResting;

    public EnergyByActionTally(List<JsonObject> rows) { _rows = rows; }

    /// <summary>The plan committed at the end of a tick; the next tick's physiology spends its energy on it.</summary>
    public void FeedBehavior(JsonObject? behavior) => _plan = behavior.S("plan") ?? "";

    /// <summary>Adds the change of the running totals since the previous snapshot to the day and the current plan.</summary>
    public void FeedPhysiology(JsonObject? physio)
    {
        var spent = physio.D("spentKcalTotal");
        var resting = physio.D("restingKcalTotal");
        var wt = physio.S("worldTime");
        if (spent is null || resting is null || string.IsNullOrEmpty(wt)) return;
        if (_lastSpent is { } ls && _lastResting is { } lr && _plan.Length > 0)
        {
            var day = wt.Split('T')[0];
            var key = (day, _plan);
            _index ??= _rows.ToDictionary(r => (r.S("day") ?? "", r.S("action") ?? ""));
            if (!_index.TryGetValue(key, out var row))
            {
                row = new JsonObject { ["day"] = day, ["action"] = _plan, ["spentKcal"] = 0.0, ["restingKcal"] = 0.0 };
                _rows.Add(row);
                _index[key] = row;
            }
            row["spentKcal"] = (row.D("spentKcal") ?? 0.0) + (spent.Value - ls);
            row["restingKcal"] = (row.D("restingKcal") ?? 0.0) + (resting.Value - lr);
        }
        _lastSpent = spent;
        _lastResting = resting;
    }
}
