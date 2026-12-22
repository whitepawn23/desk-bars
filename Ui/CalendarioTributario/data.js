const municipalityData = new Map();
// These names assign types only to bundled national CSVs. ICA follows the municipality code in each row.
const nationalCalendarFiles = new Map([
  ['retefuente.csv', { calendar: 'Retefuente', title: 'Retención en la fuente' }],
  ['iva.csv', { calendar: 'IVA', title: 'IVA' }],
  ['renta.csv', { calendar: 'Renta', title: 'Renta' }]
]);
const nationalCalendarTitles = Object.fromEntries([...nationalCalendarFiles.values()]
  .map(({ calendar, title }) => [calendar, title]));
const calendarTypes = ['Retefuente', 'IVA', 'Renta', 'ICA'];
let nationalDeadlines = [];
let municipalDeadlines = [];
let municipalityLoadFailed = true;
let eventsByCompany = new WeakMap();
const systemCatalogue = 'municipios.csv';

// Keep these keys stable across reimports so selecting an obligation and marking a deadline as done survive inventory refreshes.
const obligationId = (code, calendar, name) => JSON.stringify([code, calendar, name]);
const eventKey = ({ id, date, period }) => JSON.stringify([id, date, period]);

function parseCsv(text) {
  const headerEnd = text.indexOf('\n');
  if (headerEnd < 0) return [];
  const body = text.slice(headerEnd + 1).replace(/(?:\r?\n)+$/, '');
  if (!body) return [];
  const rows = [];
  const field = /(?:"((?:[^"]|"")*)"|([^",\r\n]*))(,|\r?\n|$)/y;
  let fields = [];
  let line = 2;
  while (true) {
    const value = field.exec(body);
    if (!value) throw new Error('Fila ' + line + ' · Campo CSV mal formado.');
    fields.push(value[1] === undefined ? value[2] : value[1].replaceAll('""', '"'));
    line += value[0].split('\n').length - 1;
    if (value[3] !== ',') {
      rows.push(fields);
      if (!value[3]) return rows;
      fields = [];
    }
  }
}

function loadMunicipalityCatalogue(catalogue) {
  municipalityData.clear();
  if (catalogue) {
    try {
      for (const [code, name, department] of parseCsv(catalogue))
        municipalityData.set(code, { code, name, department });
    } catch {
      // The failed catalogue state disables imports and preserves the last saved agenda.
    }
  }
  municipalityLoadFailed = !municipalityData.size;
}

function obligationIdentity(id) {
  if (!id.startsWith('[')) return [];
  try { return JSON.parse(id); }
  catch { return []; }
}

const obligationScope = id => obligationIdentity(id)[0];

function selectedCalendarTypes(company) {
  if (!company) return [];
  const municipalities = new Set(company.municipalities);
  const enabled = new Set();
  const ids = new Set(company.ids);
  for (const id of ids) {
    const [scope, calendar] = obligationIdentity(id);
    if ((scope && !municipalities.has(scope)) || !requirementsMet(id, ids)) continue;
    enabled.add(calendar);
  }
  return calendarTypes.filter(type => enabled.has(type));
}

function suffix(raw) {
  const match = raw.trim().match(/^(\d{2,15}|\d{1,3}(?:\.\d{3}){1,4})(?:\s*-\s*\d)?$/);
  return match ? match[1].slice(-2) : '';
}

function events(company) {
  const cached = eventsByCompany.get(company);
  if (cached) return cached;
  const selected = new Set(company.municipalities);
  const ids = new Set(company.ids);
  const active = new Set([...ids].filter(id => requirementsMet(id, ids)));
  const lastDigit = company.end.slice(-1);
  const events = new Map();
  for (const row of [...nationalDeadlines, ...municipalDeadlines]) {
    if (!active.has(row.id) || (row.code && !selected.has(row.code)) ||
        !['*', lastDigit, company.end].includes(row.digit)) continue;
    const key = eventKey(row);
    const existing = events.get(key);
    if (existing) {
      for (const origin of row.origins) existing.origins.add(origin);
    } else events.set(key, { ...row, key, origins: new Set(row.origins) });
  }
  const done = new Set(company.done);
  const deadlines = [...events.values()].map(row => ({
    ...row, done: done.has(row.key)
  })).sort((a, b) => a.date.localeCompare(b.date));
  eventsByCompany.set(company, deadlines);
  return deadlines;
}
