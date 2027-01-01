"""Shared pieces of bench_run.py and bench_compare.py: statistics, the flat metric names, JSON IO."""
import json
import math

SCHEMA = 1


def percentile(values, fraction):
    """Nearest-rank percentile, the rule PerfRecorders.Percentile uses. NaN for no values."""
    values = sorted(values)
    if not values:
        return math.nan
    rank = max(1, math.ceil(min(max(fraction, 0.0), 1.0) * len(values)))
    return values[rank - 1]


def distribution(values):
    """Spread of window values of one run. The dict is empty when nothing was measured: a missing measurement stays missing."""
    values = [v for v in values if v is not None and not math.isnan(v)]
    if not values:
        return {}
    return {
        "n": len(values),
        "mean": sum(values) / len(values),
        "p50": percentile(values, 0.50),
        "p95": percentile(values, 0.95),
        "p99": percentile(values, 0.99),
        "max": max(values),
    }


def median(values):
    values = sorted(v for v in values if v is not None and not math.isnan(v))
    if not values:
        return None
    mid = len(values) // 2
    return values[mid] if len(values) % 2 else (values[mid - 1] + values[mid]) / 2


def spread_pct(values):
    """(max - min) / median in percent over the replicates of a case; None with fewer than two values."""
    values = [v for v in values if v is not None and not math.isnan(v)]
    if len(values) < 2:
        return None
    mid = median(values)
    if not mid:
        return None
    return (max(values) - min(values)) / abs(mid) * 100.0


def load(path):
    with open(path, encoding="utf-8") as handle:
        return json.load(handle)


def dump(path, data):
    with open(path, "w", encoding="utf-8") as handle:
        json.dump(data, handle, indent=2, sort_keys=True, allow_nan=False)
        handle.write("\n")


def clean(value):
    """JSON without NaN: a missing number is null."""
    if isinstance(value, float) and (math.isnan(value) or math.isinf(value)):
        return None
    if isinstance(value, dict):
        return {k: clean(v) for k, v in value.items()}
    if isinstance(value, list):
        return [clean(v) for v in value]
    return value
