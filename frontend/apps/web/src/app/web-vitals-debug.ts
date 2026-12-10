import { onCLS, onINP, onLCP, type Metric } from 'web-vitals';

export function logWebVitals(): void {
  const report = ({ name, value, rating }: Metric) =>
    // eslint-disable-next-line no-console -- Explicitly enabled browser diagnostics.
    console.info('[web-vitals]', name, value, rating);

  onCLS(report);
  onINP(report);
  onLCP(report);
}
