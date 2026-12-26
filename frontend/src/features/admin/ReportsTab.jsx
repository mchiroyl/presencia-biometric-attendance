import { useEffect, useRef, useState } from 'react';
import { CalendarRange, Download, RefreshCw, BarChart3, CheckCircle2, Clock3, AlertTriangle, TrendingUp } from 'lucide-react';
import { api } from '../../lib/api';

function todayIso(timeZone) {
  const parts = new Intl.DateTimeFormat('en-CA', { timeZone, year: 'numeric', month: '2-digit', day: '2-digit' }).formatToParts(new Date());
  const get = type => parts.find(p => p.type === type)?.value || '';
  return `${get('year')}-${get('month')}-${get('day')}`;
}

function addDaysIso(iso, delta) {
  const date = new Date(`${iso}T12:00:00Z`);
  date.setUTCDate(date.getUTCDate() + delta);
  return date.toISOString().slice(0, 10);
}

function monthStartIso(iso) {
  return `${iso.slice(0, 7)}-01`;
}

function safeCsvCell(value) {
  return '"' + String(value ?? '').replace(/^[=+@-]/, "'$&").replaceAll('"', '""') + '"';
}

export function ReportsTab({ token, timeZone }) {
  const initialTo = todayIso(timeZone || 'America/Guatemala');
  const [from, setFrom] = useState(() => addDaysIso(initialTo, -29));
  const [to, setTo] = useState(initialTo);
  const [loading, setLoading] = useState(false);
  const [error, setError] = useState('');
  const [employeeReport, setEmployeeReport] = useState({ from: '', to: '', items: [] });
  const [dailyReport, setDailyReport] = useState({
    from: '',
    to: '',
    summary: { totalMarks: 0, totalEntries: 0, totalExits: 0, onTimeCount: 0, lateCount: 0, veryLateCount: 0, earlyExitCount: 0, punctualityRate: 0 },
    days: []
  });
  const requestId = useRef(0);

  async function load(rangeFrom = from, rangeTo = to) {
    if (!token) return;
    if (rangeFrom && rangeTo && rangeFrom > rangeTo) {
      setError('La fecha inicial no puede ser posterior a la fecha final.');
      return;
    }
    const id = ++requestId.current;
    setLoading(true);
    setError('');
    try {
      const qs = new URLSearchParams({ from: rangeFrom, to: rangeTo }).toString();
      const [employeesData, dailyData] = await Promise.all([
        api(`/admin/reports/employees?${qs}`, { token }),
        api(`/admin/reports/daily?${qs}`, { token })
      ]);
      if (id === requestId.current) {
        setEmployeeReport(employeesData);
        setDailyReport(dailyData);
      }
    } catch (e) {
      if (id === requestId.current) setError(e.message);
    } finally {
      if (id === requestId.current) setLoading(false);
    }
  }

  useEffect(() => { load(from, to); }, [token, from, to]);

  function applyPreset(days) {
    const end = todayIso(timeZone || 'America/Guatemala');
    if (days === 'month') {
      setFrom(monthStartIso(end));
      setTo(end);
    } else {
      setFrom(addDaysIso(end, -(days - 1)));
      setTo(end);
    }
  }

  function exportEmployeesCsv() {
    const lines = [
      ['Código', 'Empleado', 'Puesto', 'Salida prevista', 'Total marcajes', 'Entradas', 'Salidas', 'A tiempo', 'Llegada tarde', 'Llegada muy tarde', 'Salidas anticipadas', 'Minutos desviación total', 'Promedio min desviación'],
      ...employeeReport.items.map(r => [
        r.code, r.fullName, r.position || '', r.scheduledExit || 'Sin horario',
        r.totalMarks, r.entries, r.exits, r.onTimeCount, r.lateCount, r.veryLateCount,
        r.earlyExitCount, r.totalDeviationMinutes, r.averageDeviationMinutes
      ])
    ];
    const blob = new Blob(['\uFEFF' + lines.map(row => row.map(safeCsvCell).join(',')).join('\r\n')], { type: 'text/csv;charset=utf-8' });
    const url = URL.createObjectURL(blob);
    const a = document.createElement('a');
    a.href = url;
    a.download = `reporte-puntualidad-${from}-a-${to}.csv`;
    a.click();
    URL.revokeObjectURL(url);
  }

  const { summary, days } = dailyReport;
  const lateTotal = summary.lateCount + summary.veryLateCount;

  return (
    <div className="reports-section">
      <section className="table-card reports-filter-card" aria-label="Filtros de reporte">
        <div className="reports-filter-bar">
          <div className="reports-filter-title">
            <CalendarRange size={20} aria-hidden="true" />
            <div>
              <h2>Reportes de puntualidad</h2>
              <p>Métricas consolidadas en SQL Server mediante procedimientos almacenados.</p>
            </div>
          </div>
          <div className="reports-controls">
            <label className="inline-date-label">
              <span>Desde</span>
              <input type="date" aria-label="Fecha desde" value={from} max={to} onChange={e => setFrom(e.target.value)} />
            </label>
            <label className="inline-date-label">
              <span>Hasta</span>
              <input type="date" aria-label="Fecha hasta" value={to} min={from} onChange={e => setTo(e.target.value)} />
            </label>
            <button type="button" className="secondary-button" disabled={!employeeReport.items.length} onClick={exportEmployeesCsv}>
              <Download size={16} aria-hidden="true" />Exportar CSV
            </button>
            <button type="button" aria-label="Actualizar reportes" className="icon-button" disabled={loading} onClick={() => load(from, to)}>
              <RefreshCw size={17} className={loading ? 'spin' : ''} aria-hidden="true" />
            </button>
          </div>
        </div>
        <div className="reports-presets" role="group" aria-label="Rangos rápidos">
          <button type="button" className="preset-chip" onClick={() => applyPreset(7)}>Últimos 7 días</button>
          <button type="button" className="preset-chip" onClick={() => applyPreset(30)}>Últimos 30 días</button>
          <button type="button" className="preset-chip" onClick={() => applyPreset('month')}>Mes actual</button>
        </div>
      </section>

      {error && <div role="alert" className="inline-error">{error}</div>}

      <div className="stats-grid reports-kpis">
        <div className="stat-card">
          <span className="stat-icon"><TrendingUp size={20} aria-hidden="true" /></span>
          <span>Puntualidad en entrada</span>
          <strong className="tabular">{summary.punctualityRate}%</strong>
        </div>
        <div className="stat-card">
          <span className="stat-icon icon-ok"><CheckCircle2 size={20} aria-hidden="true" /></span>
          <span>Entradas a tiempo</span>
          <strong className="tabular">{summary.onTimeCount}</strong>
        </div>
        <div className="stat-card">
          <span className="stat-icon icon-warn"><AlertTriangle size={20} aria-hidden="true" /></span>
          <span>Tarde / muy tarde</span>
          <strong className="tabular">{lateTotal}</strong>
        </div>
        <div className="stat-card">
          <span className="stat-icon"><Clock3 size={20} aria-hidden="true" /></span>
          <span>Salidas anticipadas</span>
          <strong className="tabular">{summary.earlyExitCount}</strong>
        </div>
      </div>

      <section className="table-card">
        <div className="table-toolbar">
          <div>
            <h2>Resumen por empleado</h2>
            <p>{employeeReport.items.length} empleados en el período {from} al {to} · {summary.totalMarks} marcajes totales</p>
          </div>
        </div>
        <div className="table-scroll">
          <table>
            <thead>
              <tr>
                <th>Empleado</th>
                <th>Horario</th>
                <th>Entradas</th>
                <th>Salidas</th>
                <th>A tiempo</th>
                <th>Tarde</th>
                <th>Muy tarde</th>
                <th>Sal. ant.</th>
                <th>Desv. prom.</th>
              </tr>
            </thead>
            <tbody>
              {loading ? (
                <tr><td colSpan={9} className="empty-table">Calculando métricas en SQL Server…</td></tr>
              ) : !employeeReport.items.length ? (
                <tr>
                  <td colSpan={9} className="empty-table">
                    <BarChart3 size={30} aria-hidden="true" />
                    <strong>Sin datos en este período</strong>
                    <span>Amplía el rango de fechas para consultar marcajes registrados.</span>
                  </td>
                </tr>
              ) : (
                employeeReport.items.map(row => (
                  <tr key={row.employeeId}>
                    <td>
                      <div className="person-cell">
                        <span className="avatar">{row.fullName.split(' ').map(s => s[0]).slice(0, 2).join('')}</span>
                        <div>
                          <strong>{row.fullName}</strong>
                          <span>{row.code}{row.position ? ` · ${row.position}` : ''}</span>
                        </div>
                      </div>
                    </td>
                    <td>{row.scheduledExit ? `06:45 – ${row.scheduledExit}` : 'Sin asignar'}</td>
                    <td className="tabular">{row.entries}</td>
                    <td className="tabular">{row.exits}</td>
                    <td><span className="count-pill pill-green tabular">{row.onTimeCount}</span></td>
                    <td><span className="count-pill pill-yellow tabular">{row.lateCount}</span></td>
                    <td><span className="count-pill pill-red tabular">{row.veryLateCount}</span></td>
                    <td className="tabular">{row.earlyExitCount}</td>
                    <td className="tabular">{Number(row.averageDeviationMinutes).toFixed(1)} min</td>
                  </tr>
                ))
              )}
            </tbody>
          </table>
        </div>
      </section>

      <section className="table-card reports-daily-card">
        <div className="table-toolbar">
          <div>
            <h2>Tendencia diaria</h2>
            <p>{days.length} {days.length === 1 ? 'jornada con actividad' : 'jornadas con actividad'}</p>
          </div>
        </div>
        <div className="table-scroll">
          <table>
            <thead>
              <tr>
                <th>Fecha escolar</th>
                <th>Personas</th>
                <th>Marcajes</th>
                <th>Distribución de entradas</th>
                <th>Sal. ant.</th>
              </tr>
            </thead>
            <tbody>
              {loading ? (
                <tr><td colSpan={5} className="empty-table">Cargando tendencia diaria…</td></tr>
              ) : !days.length ? (
                <tr>
                  <td colSpan={5} className="empty-table">
                    <strong>No hay jornadas registradas</strong>
                    <span>Los días con asistencia confirmada aparecerán aquí.</span>
                  </td>
                </tr>
              ) : (
                days.map(day => {
                  const evaluated = day.onTimeCount + day.lateCount + day.veryLateCount;
                  const gPct = evaluated ? (day.onTimeCount * 100) / evaluated : 0;
                  const yPct = evaluated ? (day.lateCount * 100) / evaluated : 0;
                  const rPct = evaluated ? (day.veryLateCount * 100) / evaluated : 0;
                  return (
                    <tr key={day.schoolDate}>
                      <td className="tabular">
                        {new Intl.DateTimeFormat('es-GT', { dateStyle: 'medium', timeZone: 'UTC' }).format(new Date(`${day.schoolDate}T12:00:00Z`))}
                      </td>
                      <td className="tabular">{day.presentEmployees}</td>
                      <td className="tabular">{day.totalMarks}</td>
                      <td>
                        <div className="distribution-cell">
                          <div className="distribution-bar" role="img" aria-label={`A tiempo ${day.onTimeCount}, tarde ${day.lateCount}, muy tarde ${day.veryLateCount}`}>
                            {gPct > 0 && <span className="bar-green" style={{ width: `${gPct}%` }} />}
                            {yPct > 0 && <span className="bar-yellow" style={{ width: `${yPct}%` }} />}
                            {rPct > 0 && <span className="bar-red" style={{ width: `${rPct}%` }} />}
                          </div>
                          <small className="tabular">
                            {evaluated > 0 ? `${day.onTimeCount} / ${day.lateCount} / ${day.veryLateCount}` : 'Sin horario'}
                          </small>
                        </div>
                      </td>
                      <td className="tabular">{day.earlyExitCount}</td>
                    </tr>
                  );
                })
              )}
            </tbody>
          </table>
        </div>
      </section>
    </div>
  );
}
