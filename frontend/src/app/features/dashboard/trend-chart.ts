import { Component, ElementRef, effect, input, viewChild } from '@angular/core';
import {
  BarController, BarElement, CategoryScale, Chart, Legend, LinearScale, LineController, LineElement, PointElement, Tooltip,
} from 'chart.js';
import { DashboardPoint } from '../../core/contracts';
import { MxnPipe } from '../../shared/dates';

Chart.register(BarController, BarElement, CategoryScale, Legend, LinearScale, LineController, LineElement, PointElement, Tooltip);
Chart.defaults.font.family = '"Manrope Variable", Manrope, system-ui, sans-serif';

const days = new Intl.DateTimeFormat('es-MX', { timeZone: 'UTC', day: 'numeric', month: 'short' });
const months = new Intl.DateTimeFormat('es-MX', { timeZone: 'UTC', month: 'short', year: '2-digit' });
const money = new Intl.NumberFormat('es-MX', { style: 'currency', currency: 'MXN' });
const compactMoney = new Intl.NumberFormat('es-MX', { style: 'currency', currency: 'MXN', notation: 'compact', maximumFractionDigits: 1 });

@Component({
  selector: 'cm-trend-chart', imports: [MxnPipe],
  template: `
    <div class="dashboard-chart">
      <canvas #canvas role="img" aria-label="Citas completadas y canceladas frente a ingresos cobrados. La tabla debajo contiene los valores."></canvas>
    </div>
    <details class="chart-table">
      <summary>Ver datos de la gráfica</summary>
      <div class="table-wrap"><table class="data-table">
        <thead><tr><th scope="col">Periodo</th><th scope="col">Completadas</th><th scope="col">Canceladas</th><th scope="col">Ingresos</th></tr></thead>
        <tbody>@for (point of points(); track point.period) {
          <tr><td>{{ label(point.period) }}</td><td>{{ point.completed }}</td><td>{{ point.cancelled }}</td><td>{{ point.paidAmount | mxn }}</td></tr>
        }</tbody>
      </table></div>
    </details>
  `,
})
export class TrendChart {
  readonly points = input.required<readonly DashboardPoint[]>();
  readonly granularity = input.required<'Day' | 'Month'>();
  private readonly canvas = viewChild<ElementRef<HTMLCanvasElement>>('canvas');

  constructor() {
    effect(onCleanup => {
      const canvas = this.canvas();
      if (!canvas) return;
      const rows = this.points();
      const chart = new Chart<'bar' | 'line', number[], string>(canvas.nativeElement, {
        type: 'bar',
        data: {
          labels: rows.map(row => this.label(row.period)),
          datasets: [
            { label: 'Completadas', data: rows.map(row => row.completed), yAxisID: 'visits',
              backgroundColor: '#23746a', borderRadius: 3, maxBarThickness: 30, order: 1 },
            { label: 'Canceladas', data: rows.map(row => row.cancelled), yAxisID: 'visits',
              backgroundColor: '#c49b82', borderRadius: 3, maxBarThickness: 30, order: 1 },
            { type: 'line', label: 'Ingresos MXN', data: rows.map(row => row.paidAmount), yAxisID: 'income',
              borderColor: '#355481', backgroundColor: '#355481', borderWidth: 2, pointRadius: 2.5, tension: .2, order: 0 },
          ],
        },
        options: {
          responsive: true,
          maintainAspectRatio: false,
          animation: false,
          interaction: { mode: 'index', intersect: false },
          color: '#4f625d',
          plugins: {
            legend: { position: 'bottom', labels: { boxWidth: 12, padding: 16, usePointStyle: true } },
            tooltip: {
              callbacks: { label: item => `${item.dataset.label} · ${item.dataset.yAxisID === 'income'
                ? money.format(item.parsed.y ?? 0) : item.parsed.y ?? 0}` },
            },
          },
          scales: {
            x: { grid: { display: false }, ticks: { maxRotation: 0, maxTicksLimit: 10 } },
            visits: { beginAtZero: true, position: 'left', ticks: { precision: 0 }, grid: { color: '#e9eeeb' } },
            income: { beginAtZero: true, position: 'right', grid: { drawOnChartArea: false },
              ticks: { callback: value => compactMoney.format(Number(value)), maxTicksLimit: 5 } },
          },
        },
      });
      onCleanup(() => chart.destroy());
    });
  }

  label(period: string) {
    return (this.granularity() === 'Month' ? months : days).format(new Date(`${period}T00:00:00Z`));
  }
}
