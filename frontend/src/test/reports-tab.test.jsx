import { it, expect, vi, afterEach } from 'vitest';
import { fireEvent, render, screen, waitFor } from '@testing-library/react';
import { ReportsTab } from '../features/admin/ReportsTab';

afterEach(() => vi.unstubAllGlobals());

it('muestra KPIs, resumen por empleado y tendencia diaria desde los endpoints de reportes', async () => {
  const fetchMock = vi.fn(async url => {
    const s = String(url);
    if (s.includes('/admin/reports/employees')) {
      return {
        ok: true,
        json: async () => ({
          from: '2026-12-01',
          to: '2026-12-26',
          items: [{
            employeeId: 'e1',
            code: 'EMP-000001',
            fullName: 'Carlos Mendoza',
            position: 'Operaciones',
            scheduledExit: '12:45',
            totalMarks: 10,
            entries: 5,
            exits: 5,
            onTimeCount: 4,
            lateCount: 1,
            veryLateCount: 0,
            earlyExitCount: 1,
            totalDeviationMinutes: 12,
            averageDeviationMinutes: 1.2
          }]
        })
      };
    }
    return {
      ok: true,
      json: async () => ({
        from: '2026-12-01',
        to: '2026-12-26',
        summary: {
          totalMarks: 10,
          totalEntries: 5,
          totalExits: 5,
          onTimeCount: 4,
          lateCount: 1,
          veryLateCount: 0,
          earlyExitCount: 1,
          punctualityRate: 80
        },
        days: [{
          workDate: '2026-12-26',
          presentEmployees: 1,
          totalMarks: 2,
          entries: 1,
          exits: 1,
          onTimeCount: 1,
          lateCount: 0,
          veryLateCount: 0,
          earlyExitCount: 0
        }]
      })
    };
  });
  vi.stubGlobal('fetch', fetchMock);

  render(<ReportsTab token="test-jwt" timeZone="America/Guatemala" />);

  expect(await screen.findByText('80%')).toBeVisible();
  expect(await screen.findByText('Carlos Mendoza')).toBeVisible();
  expect(screen.getByText('EMP-000001 · Operaciones')).toBeVisible();
  expect(screen.getByText('1.2 min')).toBeVisible();
  expect(screen.getByText('1 / 0 / 0')).toBeVisible();

  fireEvent.click(screen.getByRole('button', { name: 'Últimos 7 días' }));
  await waitFor(() => expect(fetchMock.mock.calls.length).toBeGreaterThanOrEqual(4));
});

it('muestra estado vacío cuando no hay registros en el período', async () => {
  vi.stubGlobal('fetch', async url => ({
    ok: true,
    json: async () => String(url).includes('/employees')
      ? { from: '2026-12-01', to: '2026-12-26', items: [] }
      : {
          from: '2026-12-01',
          to: '2026-12-26',
          summary: { totalMarks: 0, totalEntries: 0, totalExits: 0, onTimeCount: 0, lateCount: 0, veryLateCount: 0, earlyExitCount: 0, punctualityRate: 0 },
          days: []
        }
  }));

  render(<ReportsTab token="test-jwt" timeZone="America/Guatemala" />);
  expect(await screen.findByText('Sin datos en este período')).toBeVisible();
  expect(screen.getByText('No hay jornadas registradas')).toBeVisible();
});
