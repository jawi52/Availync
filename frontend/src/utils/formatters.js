export function getInitials(name) {
  if (!name) return 'A';
  const cleaned = name
    .replace(/\([^)]*\)/g, ' ')
    .replace(/[^\p{L}\p{N}\s]/gu, ' ')
    .trim();
  const parts = cleaned.split(/\s+/).filter(Boolean);
  if (parts.length === 0) return 'A';
  if (parts.length === 1) return parts[0].slice(0, 2).toUpperCase();
  return (parts[0][0] + parts[parts.length - 1][0]).toUpperCase();
}

export function formatPkr(amount) {
  if (amount === null || amount === undefined || Number.isNaN(Number(amount))) {
    return 'Quote required';
  }
  return `PKR ${Number(amount).toLocaleString('en-PK', { maximumFractionDigits: 0 })}`;
}

export function formatMinutesToTime(minutes) {
  if (minutes === null || minutes === undefined) return '--';
  const h24 = Math.floor(minutes / 60);
  const m = minutes % 60;
  const period = h24 >= 12 && h24 < 24 ? 'PM' : 'AM';
  const h12 = h24 % 12 === 0 ? 12 : h24 % 12;
  return `${String(h12).padStart(2, '0')}:${String(m).padStart(2, '0')} ${period}`;
}

export function timeStringToMinutes(timeStr) {
  if (!timeStr) return 0;
  const [h, m] = timeStr.split(':').map(Number);
  return h * 60 + m;
}

export function minutesToTimeInput(minutes) {
  const h = Math.floor(minutes / 60);
  const m = minutes % 60;
  return `${String(h).padStart(2, '0')}:${String(m).padStart(2, '0')}`;
}

export function formatDateTimePkt(isoString) {
  if (!isoString) return 'Flexible';
  const d = new Date(isoString);
  if (Number.isNaN(d.getTime())) return isoString;
  return d.toLocaleString('en-PK', {
    timeZone: 'Asia/Karachi',
    dateStyle: 'medium',
    timeStyle: 'short',
  });
}

export function toUtcIsoWholeSeconds(dateStr, timeStr) {
  if (!dateStr || !timeStr) return null;

  const dt = new Date(`${dateStr}T${timeStr}:00+05:00`);
  if (Number.isNaN(dt.getTime())) return null;
  return dt.toISOString().replace(/\.\d{3}Z$/, 'Z');
}

/**
 * Returns the next upcoming weekday (Mon-Fri) 10:00-12:00 PKT window (05:00-07:00 UTC)
 * so default offer/counteroffer proposals always fall inside standard working schedules.
 */
export function defaultNextWeekdayWindowUtc() {
  const d = new Date(Date.now() + 86400000);
  while (d.getUTCDay() === 0 || d.getUTCDay() === 6) {
    d.setUTCDate(d.getUTCDate() + 1);
  }
  d.setUTCHours(5, 0, 0, 0);
  return {
    start: d.toISOString().replace(/\.\d{3}Z$/, 'Z'),
    end: new Date(d.getTime() + 7200000).toISOString().replace(/\.\d{3}Z$/, 'Z'),
  };
}

export const DAYS_OF_WEEK = [
  { value: 1, label: 'Monday', short: 'M' },
  { value: 2, label: 'Tuesday', short: 'T' },
  { value: 3, label: 'Wednesday', short: 'W' },
  { value: 4, label: 'Thursday', short: 'T' },
  { value: 5, label: 'Friday', short: 'F' },
  { value: 6, label: 'Saturday', short: 'S' },
  { value: 0, label: 'Sunday', short: 'S' },
];
