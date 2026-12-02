
import csv
import sys
import statistics
from pathlib import Path

import matplotlib
matplotlib.use("Agg")
import matplotlib.pyplot as plt


ROOT = Path(__file__).resolve().parents[1]
RESULTS = ROOT / "results"
MANIFEST = RESULTS / "experiment_manifest.csv"
FIGURES = RESULTS / "figures"
SUMMARY = RESULTS / "analysis_summary.csv"

SCENARIOS = ["normal", "slow", "fast", "variable"]

SCENARIO_LABELS = {
    "normal": "Normal driving",
    "slow": "Slow driving",
    "fast": "Fast driving",
    "variable": "Variable speed",
    "stop_test": "Player stop test",
}

MODE_LABELS = {
    "baseline": "Baseline (RB OFF)",
    "rubber_band": "Rubber Banding (RB ON)",
    "diagnostic": "Diagnostic",
}

REQUIRED_COLUMNS = {
    "elapsed_time_s",
    "player_speed_mps",
    "ai_speed_mps",
    "time_gap_valid",
    "signed_time_gap_s",
    "ai_target_speed_mps",
    "rubber_band_multiplier",
    "ai_is_recovering",
}


def number(row, field):
    try:
        return float(row[field])
    except (ValueError, TypeError, KeyError):
        return None


def is_valid(value):
    return str(value).strip().lower() in ("1", "true", "yes")


def read_telemetry(path):
    with open(path, "r", newline="", encoding="utf-8-sig") as file:
        reader = csv.DictReader(file)

        missing = REQUIRED_COLUMNS - set(reader.fieldnames or [])

        if missing:
            raise ValueError(
                f"{path.name}: missing columns: {', '.join(sorted(missing))}"
            )

        return list(reader)


def calculate_metrics(rows, filename, scenario, mode):
    valid_rows = [
        row for row in rows
        if is_valid(row["time_gap_valid"])
        and number(row, "signed_time_gap_s") is not None
    ]

    gaps = [
        number(row, "signed_time_gap_s")
        for row in valid_rows
    ]

    player_speeds = [
        number(row, "player_speed_mps")
        for row in rows
    ]

    ai_speeds = [
        number(row, "ai_speed_mps")
        for row in rows
    ]

    multipliers = [
        number(row, "rubber_band_multiplier")
        for row in rows
    ]

    player_speeds = [x for x in player_speeds if x is not None]
    ai_speeds = [x for x in ai_speeds if x is not None]
    multipliers = [x for x in multipliers if x is not None]

    within = [x for x in gaps if abs(x) <= 3]

    duration = number(rows[-1], "elapsed_time_s") if rows else 0

    return {
        "filename": filename,
        "scenario": scenario,
        "mode": mode,
        "duration_sec": round(duration or 0, 3),
        "total_samples": len(rows),
        "valid_gap_samples": len(valid_rows),
        "invalid_gap_samples": len(rows) - len(valid_rows),
        "gap_valid_percent": round(
            100 * len(valid_rows) / len(rows), 2
        ) if rows else 0,
        "within_3_samples": len(within),
        "within_3_sec_percent": round(
            100 * len(within) / len(gaps), 2
        ) if gaps else 0,
        "average_signed_gap_sec": round(
            statistics.mean(gaps), 3
        ) if gaps else "",
        "average_absolute_gap_sec": round(
            statistics.mean(abs(x) for x in gaps), 3
        ) if gaps else "",
        "minimum_gap_sec": round(min(gaps), 3) if gaps else "",
        "maximum_gap_sec": round(max(gaps), 3) if gaps else "",
        "maximum_absolute_gap_sec": round(
            max(abs(x) for x in gaps), 3
        ) if gaps else "",
        "player_avg_speed_mps": round(
            statistics.mean(player_speeds), 3
        ) if player_speeds else "",
        "ai_avg_speed_mps": round(
            statistics.mean(ai_speeds), 3
        ) if ai_speeds else "",
        "rb_avg_multiplier": round(
            statistics.mean(multipliers), 3
        ) if multipliers else "",
        "rb_min_multiplier": round(min(multipliers), 3) if multipliers else "",
        "rb_max_multiplier": round(max(multipliers), 3) if multipliers else "",
        "recovery_samples": sum(
            is_valid(row["ai_is_recovering"])
            for row in rows
        ),
        "_rows": rows,
    }


def save_summary(records):
    columns = [
        key for key in records[0]
        if key != "_rows"
    ]

    with open(SUMMARY, "w", newline="", encoding="utf-8-sig") as file:
        writer = csv.DictWriter(file, fieldnames=columns)
        writer.writeheader()

        for record in records:
            writer.writerow({
                key: record[key] for key in columns
            })

    print(f"Summary saved: {SUMMARY}")


def save_compliance_chart(records):
    included = [
        record for record in records
        if record["mode"] in ("baseline", "rubber_band")
    ]

    modes = ["baseline", "rubber_band"]
    x_positions = list(range(len(SCENARIOS)))
    width = 0.36

    fig, ax = plt.subplots(figsize=(11, 6))

    for index, mode in enumerate(modes):
        values = []

        for scenario in SCENARIOS:
            match = next(
                (
                    r for r in included
                    if r["scenario"] == scenario
                    and r["mode"] == mode
                ),
                None
            )

            values.append(
                match["within_3_sec_percent"] if match else 0
            )

        positions = [
            x + (index - 0.5) * width
            for x in x_positions
        ]

        bars = ax.bar(
            positions,
            values,
            width,
            label=MODE_LABELS[mode]
        )

        ax.bar_label(
            bars,
            fmt="%.1f%%",
            padding=3
        )

    ax.set_title("Time within the ±3-second target")
    ax.set_ylabel("Valid samples within target (%)")
    ax.set_xlabel("Driving scenario")
    ax.set_xticks(x_positions)
    ax.set_xticklabels(
        [SCENARIO_LABELS[s] for s in SCENARIOS]
    )
    ax.set_ylim(0, 110)
    ax.grid(axis="y", alpha=0.25)
    ax.legend()

    fig.tight_layout()
    path = FIGURES / "comparison_within_3_seconds.png"
    fig.savefig(path, dpi=160)
    plt.close(fig)

    print(f"Figure saved: {path}")


def save_mean_gap_chart(records):
    modes = ["baseline", "rubber_band"]
    x_positions = list(range(len(SCENARIOS)))
    width = 0.36

    fig, ax = plt.subplots(figsize=(11, 6))

    for index, mode in enumerate(modes):
        values = []

        for scenario in SCENARIOS:
            match = next(
                (
                    r for r in records
                    if r["scenario"] == scenario
                    and r["mode"] == mode
                ),
                None
            )

            values.append(
                float(match["average_signed_gap_sec"])
                if match and match["average_signed_gap_sec"] != ""
                else 0
            )

        positions = [
            x + (index - 0.5) * width
            for x in x_positions
        ]

        bars = ax.bar(
            positions,
            values,
            width,
            label=MODE_LABELS[mode]
        )

        ax.bar_label(bars, fmt="%.2f", padding=3)

    ax.axhline(0, linewidth=1)
    ax.set_title("Mean signed time gap")
    ax.set_ylabel("Time gap (seconds)")
    ax.set_xlabel("Driving scenario")
    ax.set_xticks(x_positions)
    ax.set_xticklabels(
        [SCENARIO_LABELS[s] for s in SCENARIOS]
    )
    ax.grid(axis="y", alpha=0.25)
    ax.legend()

    fig.tight_layout()
    path = FIGURES / "mean_signed_gap.png"
    fig.savefig(path, dpi=160)
    plt.close(fig)

    print(f"Figure saved: {path}")


def save_gap_timelines(records):
    for scenario in SCENARIOS:
        fig, ax = plt.subplots(figsize=(12, 6))

        found = False

        for mode in ("baseline", "rubber_band"):
            match = next(
                (
                    r for r in records
                    if r["scenario"] == scenario
                    and r["mode"] == mode
                ),
                None
            )

            if not match:
                continue

            times = []
            gaps = []

            for row in match["_rows"]:
                if not is_valid(row["time_gap_valid"]):
                    continue

                time_value = number(row, "elapsed_time_s")
                gap_value = number(row, "signed_time_gap_s")

                if time_value is None or gap_value is None:
                    continue

                times.append(time_value)
                gaps.append(gap_value)

            if times:
                found = True
                ax.plot(
                    times,
                    gaps,
                    label=MODE_LABELS[mode],
                    linewidth=1.2
                )

        if not found:
            plt.close(fig)
            continue

        ax.axhline(3, linestyle="--", linewidth=1, label="+3 seconds")
        ax.axhline(-3, linestyle="--", linewidth=1, label="-3 seconds")
        ax.axhline(0, linewidth=0.8)

        ax.set_title(
            f"Time gap over time: {SCENARIO_LABELS[scenario]}"
        )
        ax.set_xlabel("Elapsed time (seconds)")
        ax.set_ylabel("Signed time gap (seconds)")
        ax.grid(alpha=0.25)
        ax.legend()

        fig.tight_layout()
        path = FIGURES / f"gap_{scenario}.png"
        fig.savefig(path, dpi=160)
        plt.close(fig)

        print(f"Figure saved: {path}")


def save_multiplier_chart(records):
    fig, ax = plt.subplots(figsize=(12, 6))
    found = False

    for scenario in SCENARIOS:
        match = next(
            (
                r for r in records
                if r["scenario"] == scenario
                and r["mode"] == "rubber_band"
            ),
            None
        )

        if not match:
            continue

        times = []
        values = []

        for row in match["_rows"]:
            time_value = number(row, "elapsed_time_s")
            multiplier = number(row, "rubber_band_multiplier")

            if time_value is not None and multiplier is not None:
                times.append(time_value)
                values.append(multiplier)

        if times:
            found = True
            ax.plot(
                times,
                values,
                label=SCENARIO_LABELS[scenario],
                linewidth=1
            )

    if found:
        ax.axhline(1.0, linestyle="--", linewidth=1)
        ax.set_title("Rubber Banding multiplier over time")
        ax.set_xlabel("Elapsed time (seconds)")
        ax.set_ylabel("Speed multiplier")
        ax.grid(alpha=0.25)
        ax.legend()

        fig.tight_layout()
        path = FIGURES / "rubber_band_multiplier.png"
        fig.savefig(path, dpi=160)
        print(f"Figure saved: {path}")

    plt.close(fig)


def main():
    if not MANIFEST.exists():
        print(f"Manifest not found: {MANIFEST}")
        return 1

    RESULTS.mkdir(parents=True, exist_ok=True)
    FIGURES.mkdir(parents=True, exist_ok=True)

    records = []
    missing_files = []

    with open(MANIFEST, "r", newline="", encoding="utf-8-sig") as file:
        manifest = csv.DictReader(file)

        for item in manifest:
            filename = item["filename"].strip()
            scenario = item["scenario"].strip()
            mode = item["mode"].strip()

            csv_path = RESULTS / filename

            if not csv_path.exists():
                missing_files.append(filename)
                continue

            rows = read_telemetry(csv_path)

            if not rows:
                print(f"Warning: empty CSV: {filename}")
                continue

            records.append(
                calculate_metrics(
                    rows,
                    filename,
                    scenario,
                    mode
                )
            )

    if missing_files:
        print("Missing CSV files:")
        for filename in missing_files:
            print(f"  - {filename}")
        print("Copy all experiment CSV files into results/ and run again.")
        return 1

    if not records:
        print("No telemetry records were loaded.")
        return 1

    save_summary(records)
    save_compliance_chart(records)
    save_mean_gap_chart(records)
    save_gap_timelines(records)
    save_multiplier_chart(records)

    print("\n========== ANALYSIS COMPLETE ==========")
    print(f"CSV summary: {SUMMARY}")
    print(f"Figures: {FIGURES}")
    print(f"Experiments processed: {len(records)}")

    return 0


if __name__ == "__main__":
    sys.exit(main())
