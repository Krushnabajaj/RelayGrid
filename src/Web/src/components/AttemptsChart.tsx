import { useState } from "react";
import type { SeriesPoint, StatsWindow } from "../api/types";

const BUCKET_MS: Record<StatsWindow, number> = { "1h": 5 * 60_000, "24h": 3_600_000, "7d": 6 * 3_600_000 };

export interface Bucket {
  start: Date;
  attempts: number;
  succeeded: number;
  failed: number;
  p95Ms: number | null;
}

/**
 * The API returns only buckets that had attempts (bucketed from `since`). Fill the gaps with zeros so the time
 * axis is honest: an hour with nothing in it shows as nothing, not as a missing column.
 */
export function fillBuckets(series: SeriesPoint[], window: StatsWindow, since: string, until: string): Bucket[] {
  const size = BUCKET_MS[window];
  const start = new Date(since).getTime();
  const end = new Date(until).getTime();
  const count = Math.max(1, Math.ceil((end - start) / size));
  const buckets: Bucket[] = Array.from({ length: count }, (_, i) => ({
    start: new Date(start + i * size),
    attempts: 0,
    succeeded: 0,
    failed: 0,
    p95Ms: null,
  }));
  for (const point of series) {
    const index = Math.round((new Date(point.bucket).getTime() - start) / size);
    const bucket = buckets[Math.min(Math.max(index, 0), count - 1)];
    if (!bucket) continue;
    bucket.attempts += point.attempts;
    bucket.succeeded += point.succeeded;
    bucket.failed += point.failed;
    bucket.p95Ms = point.p95Ms;
  }
  return buckets;
}

/** A round axis maximum for whole-number counts; its half is a whole number too where possible. */
export function niceMax(value: number): number {
  if (value <= 2) return 2;
  if (value <= 10) return value % 2 === 0 ? value : value + 1;
  const magnitude = 10 ** Math.floor(Math.log10(value));
  const step = [1, 2, 3, 4, 5, 6, 8, 10].find((m) => m * magnitude >= value) ?? 10;
  return step * magnitude;
}

const plural = (n: number, one: string, many: string) => `${n.toLocaleString()} ${n === 1 ? one : many}`;

const timeFormat = (window: StatsWindow) =>
  new Intl.DateTimeFormat(undefined, window === "7d" ? { weekday: "short", hour: "2-digit", hour12: false } : { hour: "2-digit", minute: "2-digit", hour12: false });

/**
 * Attempts per time bucket, stacked: succeeded at the base, not succeeded (retryable or failed) on top with a
 * hatch, so the two read apart without colour. Legend, per-column tooltip on hover/focus, and a table view.
 */
export function AttemptsChart({ buckets, window }: { buckets: Bucket[]; window: StatsWindow }) {
  const [active, setActive] = useState<number | null>(null);
  const max = niceMax(Math.max(0, ...buckets.map((b) => b.attempts)));
  const fmt = timeFormat(window);
  const labelEvery = Math.ceil(buckets.length / 6);

  return (
    <figure className="chart" aria-labelledby="attempts-chart-title">
      <figcaption className="chart-head">
        <span id="attempts-chart-title" className="strong ui-text">
          Delivery attempts per {window === "1h" ? "5 minutes" : window === "24h" ? "hour" : "6 hours"}
        </span>
        <span className="chart-legend" aria-hidden="true">
          <span>
            <span className="swatch swatch-succeeded" /> Succeeded
          </span>
          <span>
            <span className="swatch swatch-failed" /> Not succeeded
          </span>
        </span>
      </figcaption>
      <div className="chart-body">
        <div className="chart-axis" aria-hidden="true">
          <span className="caption num">{max.toLocaleString()}</span>
          <span className="caption num">{(max / 2).toLocaleString()}</span>
          <span className="caption num">0</span>
        </div>
        <div className="chart-plot" onMouseLeave={() => setActive(null)}>
          <span className="chart-grid" style={{ bottom: "50%" }} aria-hidden="true" />
          {buckets.map((b, i) => {
            const label = `${fmt.format(b.start)}: ${plural(b.attempts, "attempt", "attempts")}, ${b.succeeded} succeeded, ${b.failed} not succeeded${b.p95Ms !== null ? `, p95 ${b.p95Ms} ms` : ""}`;
            return (
              <div
                key={b.start.toISOString()}
                className="chart-col"
                tabIndex={0}
                role="img"
                aria-label={label}
                onMouseEnter={() => setActive(i)}
                onFocus={() => setActive(i)}
                onBlur={() => setActive(null)}
              >
                <div className="chart-stack" style={{ height: `${(b.attempts / max) * 100}%` }}>
                  {b.failed > 0 && <span className="seg seg-failed" style={{ flexGrow: b.failed }} />}
                  {b.succeeded > 0 && <span className="seg seg-succeeded" style={{ flexGrow: b.succeeded }} />}
                </div>
                {active === i && (
                  <div className={`chart-tip${i > buckets.length / 2 ? " tip-left" : ""}`} role="tooltip">
                    <p className="caption muted">{fmt.format(b.start)}</p>
                    <p className="ui-text num">
                      {plural(b.attempts, "attempt", "attempts")}
                      <br />
                      {b.succeeded.toLocaleString()} succeeded · {b.failed.toLocaleString()} not
                      {b.p95Ms !== null && (
                        <>
                          <br />
                          p95 {b.p95Ms.toLocaleString()} ms
                        </>
                      )}
                    </p>
                  </div>
                )}
              </div>
            );
          })}
        </div>
      </div>
      <div className="chart-x" aria-hidden="true">
        {buckets.map((b, i) => (
          <span key={b.start.toISOString()} className="caption">
            {i % labelEvery === 0 ? fmt.format(b.start) : ""}
          </span>
        ))}
      </div>
      <details className="chart-table">
        <summary className="caption">Show as table</summary>
        <div className="table-wrap responsive">
          <table className="table responsive">
            <caption className="visually-hidden">Attempts per bucket</caption>
            <thead>
              <tr>
                <th scope="col">From</th>
                <th scope="col" className="num">
                  Attempts
                </th>
                <th scope="col" className="num">
                  Succeeded
                </th>
                <th scope="col" className="num">
                  Not succeeded
                </th>
                <th scope="col" className="num">
                  p95 ms
                </th>
              </tr>
            </thead>
            <tbody>
              {buckets
                .filter((b) => b.attempts > 0)
                .map((b) => (
                  <tr key={b.start.toISOString()}>
                    <td data-label="From">{fmt.format(b.start)}</td>
                    <td data-label="Attempts" className="num mono">{b.attempts}</td>
                    <td data-label="Succeeded" className="num mono">{b.succeeded}</td>
                    <td data-label="Not succeeded" className="num mono">{b.failed}</td>
                    <td data-label="p95 ms" className="num mono">{b.p95Ms ?? "—"}</td>
                  </tr>
                ))}
            </tbody>
          </table>
        </div>
      </details>
    </figure>
  );
}
