const taxCsvHeader = 'codigo,calendario,obligacion,periodo,fecha,ultimo_digito,seccion';
let csvFiles = [];
const municipalCoverage = new Map();
const obligationSections = new Map();
const nationalRequirements = new Map();
const obligationNames = new Intl.Collator('es');
const compareObligationChoices = ([, first], [, second]) => obligationNames.compare(first, second);

const csvSection = value => value.trim().normalize('NFC');

function validateTaxCsv(csv, requiredType) {
  if (csv.trim().split(/\r?\n/)[0] !== taxCsvHeader)
    throw new Error('Usa el encabezado del ejemplo con siete columnas. La última, seccion, es obligatoria.');
  const rows = parseCsv(csv);
  if (!rows.length) throw new Error('El archivo no contiene vencimientos.');
  const seen = new Set();
  const groups = new Map();
  for (const [index, row] of rows.entries()) {
    const [code, calendar, name, period, date, digit, groupValue] = row;
    const parsed = new Date(date + 'T00:00:00Z');
    const fail = message => { throw new Error('Fila ' + (index + 2) + ' · ' + message); };
    if (row.length !== 7) fail('Se esperaban siete columnas separadas por comas.');
    if (!calendarTypes.includes(calendar)) fail('El calendario debe ser Retefuente, IVA, Renta o ICA.');
    const municipal = calendar === 'ICA';
    if (requiredType && requiredType !== calendar)
      fail('El calendario no coincide con el tipo asignado al archivo del sistema.');
    if (municipal && !municipalityData.has(code)) fail('Código DIVIPOLA desconocido. Usa cinco cifras del catálogo.');
    if (!municipal && code) fail('Deja el código vacío para un calendario nacional.');
    if (!name.trim() || name.length > 100) fail('Indica el nombre de la obligación, con hasta 100 caracteres.');
    if (!period.trim() || period.length > 60) fail('Indica un período de hasta 60 caracteres.');
    if (!/^\d{4}-\d{2}-\d{2}$/.test(date) || Number.isNaN(+parsed) || parsed.toISOString().slice(0, 10) !== date)
      fail('La fecha «' + date + '» no existe o no cumple el formato AAAA-MM-DD.');
    if (!(municipal ? /^[0-9*]$/ : /^(?:[0-9]{1,2}|\*)$/).test(digit))
      fail('La terminación del NIT no es válida.');
    const group = csvSection(groupValue);
    if (!group || group.length > 60 || /[\u0000-\u001f\u007f]/u.test(groupValue))
      fail('Escribe una sección obligatoria en una sola línea, de hasta 60 caracteres.');
    const id = obligationId(code, calendar, name);
    const previous = groups.get(id) ?? obligationSections.get(id);
    if (previous && previous !== group)
      fail('«' + name + '» (' + (code || calendar) + ') ya pertenece a la sección «' + previous + '». Usa la misma sección en todos sus CSV.');
    groups.set(id, group);
    const key = JSON.stringify(row.slice(0, 6));
    if (seen.has(key)) fail('Se repite un vencimiento.');
    seen.add(key);
  }
  return rows;
}

// Rebuild lookup tables from the entire accepted inventory. System files establish group definitions before user files.
function setImportedCalendars(files, systemFiles = []) {
  loadMunicipalityCatalogue(systemFiles.find(file => file.name.toLowerCase() === systemCatalogue)?.csv);
  municipalCoverage.clear();
  obligationSections.clear();
  nationalDeadlines = [];
  municipalDeadlines = [];
  eventsByCompany = new WeakMap();
  const seen = new Map();
  csvFiles = [...systemFiles.filter(file => file.name.toLowerCase() !== systemCatalogue)
    .map(file => ({ ...file, origin: 'system' })),
    ...files.map(file => ({ ...file, origin: 'user' }))].map(({ name, csv, error, origin }) => {
    const system = origin === 'system';
    const national = system ? nationalCalendarFiles.get(name.toLowerCase()) : undefined;
    const entry = { name, origin, id: origin + ':' + name, title: national?.title };
    if (error) return { ...entry, error };
    try {
      const rows = validateTaxCsv(csv, system ? national?.calendar ?? 'ICA' : undefined);
      const municipalities = new Set();
      const calendarOrigin = system ? 'system' : 'user';
      for (const [code, calendar, name, period, date, digit, groupValue] of rows) {
        const id = obligationId(code, calendar, name);
        obligationSections.set(id, csvSection(groupValue));
        const deadline = {
          code, id, calendar, name, period, date, digit,
          source: code ? municipalityData.get(code).name : 'DIAN',
          origins: new Set()
        };
        if (code) {
          municipalities.add(deadline.source);
          if (!municipalCoverage.has(code)) municipalCoverage.set(code, {
            years: new Set(), choices: new Map(), origins: new Set()
          });
          const coverage = municipalCoverage.get(code);
          coverage.years.add(date.slice(0, 4));
          coverage.choices.set(id, name);
          coverage.origins.add(calendarOrigin);
        }
        const key = JSON.stringify([eventKey(deadline), digit]);
        if (!seen.has(key)) {
          seen.set(key, deadline);
          (code ? municipalDeadlines : nationalDeadlines).push(deadline);
        }
        seen.get(key).origins.add(calendarOrigin);
      }
      return { ...entry, rows, municipalities: [...municipalities] };
    } catch (error) {
      return { ...entry, error: error.message };
    }
  });
  nationalRequirements.clear();
  for (const [id, section] of obligationSections) {
    const [, calendar] = obligationIdentity(id);
    if (calendar !== 'IVA' && calendar !== 'Renta') continue;
    const parent = obligationId('', calendar, section);
    if (parent !== id && obligationSections.has(parent)) nationalRequirements.set(id, parent);
  }
  nationalDeadlines.sort((a, b) => calendarTypes.indexOf(a.calendar) - calendarTypes.indexOf(b.calendar));
}

// A cycle cannot satisfy the prerequisites, even if all its nodes occur in a saved selection.
function requirementsMet(id, selected) {
  const visited = new Set([id]);
  for (let parent = nationalRequirements.get(id); parent; parent = nationalRequirements.get(parent)) {
    if (!selected.has(parent) || visited.has(parent)) return false;
    visited.add(parent);
  }
  return true;
}

function distinctObligations(rows) {
  return [...new Map(rows.map(row => [row.id, row.name]))].sort(compareObligationChoices);
}

function coverageFor(code) {
  const coverage = municipalCoverage.get(code);
  if (!coverage) return { years: [], choices: [], origins: new Set() };
  return { ...coverage, years: [...coverage.years].sort(), choices: [...coverage.choices].sort(compareObligationChoices) };
}

function obligationChoiceGroups(choices) {
  const groups = new Map();
  for (const [id, caption] of choices) {
    const group = obligationSections.get(id);
    if (!groups.has(group)) groups.set(group, []);
    groups.get(group).push([id, caption]);
  }
  return [...groups].sort(([first], [second]) => obligationNames.compare(first, second));
}

const taxCsvColumnHelp = {
  codigo: 'Código DIVIPOLA de cinco cifras para ICA, incluidos los ceros iniciales. Déjalo vacío en Retefuente, IVA y Renta.',
  calendario: 'Tipo fijo de calendario: Retefuente, IVA, Renta o ICA.',
  obligacion: 'Nombre libre que se mostrará tal como lo escribas. Usa el mismo nombre en todas las filas de una obligación.',
  periodo: 'Periodo al que corresponde la obligación. Es texto: por ejemplo, «2026» o «Ene–feb 2027». Puede ser diferente del año en que vence.',
  fecha: 'Fecha límite en formato AAAA-MM-DD. Ejemplo: 2027-04-16. Usa dos cifras para el mes y para el día.',
  ultimo_digito: 'Un dígito para ICA, uno o dos para calendarios nacionales, o * si aplica a todos. Excluye el dígito de verificación.',
  seccion: 'Columna obligatoria. Las obligaciones de una sección se excluyen entre sí. En IVA y Renta, si la sección coincide exactamente con el nombre de otra obligación del mismo calendario, esa obligación es requisito.'
};
const exampleTaxRows = [
  ['68001', 'ICA', 'Anual', '2026', '2027-04-16', '2', 'Grupo A'],
  ['68001', 'ICA', 'Bimestral', 'Ene–feb 2027', '2027-03-12', '*', 'Grupo A'],
  ['68001', 'ICA', 'Declaración de ReteICA', 'Ene–feb 2027', '2027-03-19', '*', 'Grupo B'],
  ['', 'IVA', 'Declaración', 'Anual 2026', '2027-02-16', '*', 'Sección A'],
  ['', 'IVA', 'Transferencia', 'Ene–feb 2027', '2027-03-16', '*', 'Declaración']
];

let csvPageSize = 10;

function clearImportPreview(container) {
  container.replaceChildren();
  container.removeAttribute('tabindex');
  container.removeAttribute('role');
  container.removeAttribute('aria-labelledby');
  document.getElementById('csv-pagination').hidden = true;
}

function renderImportPreview(rows, container, example = false) {
  clearImportPreview(container);
  const table = document.createElement('table');
  table.createCaption().textContent = example ? 'Ejemplo de columnas' : rows.length.toLocaleString('es-CO') + ' filas en el archivo';
  const heading = table.createTHead().insertRow();
  for (const title of taxCsvHeader.split(',')) {
    const cell = document.createElement('th');
    cell.scope = 'col';
    const trigger = document.createElement('button');
    trigger.type = 'button';
    trigger.className = 'column-help-button';
    trigger.textContent = '?';
    trigger.setAttribute('aria-label', 'Ayuda sobre ' + title);
    trigger.dataset.tooltip = taxCsvColumnHelp[title];
    trigger.dataset.tooltipHeading = title.replaceAll('_', ' ');
    cell.append(title, trigger);
    heading.append(cell);
  }
  const body = table.createTBody();
  container.append(table);
  function renderRows(visibleRows) {
    body.replaceChildren();
    for (const row of visibleRows) {
      const tr = body.insertRow();
      for (const value of row) tr.insertCell().textContent = value;
    }
    container.scrollTop = 0;
  }
  if (example) {
    renderRows(rows);
    return;
  }

  container.tabIndex = 0;
  container.setAttribute('role', 'region');
  container.setAttribute('aria-labelledby', 'csv-content-title');
  const pagination = document.getElementById('csv-pagination');
  const sizePicker = document.getElementById('csv-page-size');
  const summary = document.getElementById('csv-page-summary');
  const pages = document.getElementById('csv-pages');
  sizePicker.innerHTML = configurationControls.render({
    key: 'csvPageSize', kind: 'dropdown', label: 'Filas por página', required: true,
    options: [10, 25, 50].map(size => ({ value: String(size), label: String(size) })),
    value: String(csvPageSize)
  }, 'csv-page-size');
  sizePicker.oninput = () => {
    csvPageSize = Number(sizePicker.querySelector('input[type="hidden"]').value);
    selectPage(1);
  };

  function selectPage(page, restoreFocus = false) {
    const pageCount = Math.ceil(rows.length / csvPageSize);
    const start = (page - 1) * csvPageSize;
    renderRows(rows.slice(start, start + csvPageSize));
    summary.textContent = 'Página ' + page + ' de ' + pageCount;
    pages.replaceChildren();

    function addButton(text, label, target, disabled = false) {
      const button = document.createElement('button');
      button.type = 'button';
      button.className = 'ghost';
      button.textContent = text;
      button.setAttribute('aria-label', label);
      button.disabled = disabled;
      button.onclick = () => selectPage(target, true);
      pages.append(button);
      return button;
    }

    addButton('‹', 'Página anterior', page - 1, page === 1);
    const visible = [...new Set([1, page - 1, page, page + 1, pageCount])]
      .filter(number => number >= 1 && number <= pageCount)
      .sort((a, b) => a - b);
    let previous = 0;
    let currentButton;
    for (const number of visible) {
      if (number - previous === 2) addButton(previous + 1, 'Página ' + (previous + 1), previous + 1);
      else if (number - previous > 2) {
        const gap = document.createElement('span');
        gap.textContent = '…';
        gap.setAttribute('aria-hidden', 'true');
        pages.append(gap);
      }
      const button = addButton(number, 'Página ' + number, number);
      if (number === page) {
        button.setAttribute('aria-current', 'page');
        currentButton = button;
      }
      previous = number;
    }
    addButton('›', 'Página siguiente', page + 1, page === pageCount);
    if (restoreFocus) currentButton.focus({ preventScroll: true });
  }
  pagination.hidden = false;
  selectPage(1);
}
