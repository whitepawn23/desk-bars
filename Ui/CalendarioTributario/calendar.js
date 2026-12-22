const $ = (id) => document.getElementById(id);
const host = location.hostname === 'desk-bars.invalid' ? window.chrome?.webview : undefined;
const admin = new URLSearchParams(location.search).has('admin');
if (admin) document.documentElement.classList.add('tax-admin');
else if (host) document.documentElement.classList.add('desktop-calendar');
const key = 'deskbars.calendario-tributario';
let importedDataReady = false;
let panelActive = false;
let inventoryError = '';
const state = JSON.parse(localStorage.getItem(key) || '{"profiles":[],"index":0}');
for (const company of state.profiles) {
  if (company.companyId) continue;
  company.companyId = crypto.randomUUID();
  state.refreshCompanyIds = true;
}
if (state.refreshCompanyIds) localStorage.setItem(key, JSON.stringify(state));
const profile = () => state.profiles[state.index];
const iso = (d) => d.toISOString().slice(0, 10);
const today = () => iso(new Date(Date.now() - 5 * 3600000)); // Colombia, UTC−5
const monthOf = (date) => date.slice(0, 7);
const monthNames =
  'Enero Febrero Marzo Abril Mayo Junio Julio Agosto Septiembre Octubre Noviembre Diciembre'.split(' ');
const fold = (s) =>
  s
    .normalize('NFD')
    .replace(/[\u0300-\u036f]/g, '')
    .toLowerCase();
let month = monthOf(today()),
  day = '',
  browse = false,
  editing = false,
  historyMode = false;
const dialog = document.querySelector('dialog');
const companyRemoval = $('company-removal');
const adminTablist = document.querySelector('.admin-nav');
const deadlineTablist = document.querySelector('.deadline-views');
const adminTabs = [...adminTablist.querySelectorAll('[role="tab"]')];
const deadlineTabs = [...deadlineTablist.querySelectorAll('[role="tab"]')];
function showAdminSection(section) {
  $('company-actions').hidden = section !== 'company-section';
  $('remove').hidden = section !== 'company-section' || !editing;
  for (const button of adminTabs) {
    const id = button.getAttribute('aria-controls');
    const active = id === section;
    button.setAttribute('aria-selected', String(active));
    button.tabIndex = active ? 0 : -1;
    $(id).hidden = !active;
  }
  positionTabMarker(adminTablist);
}
function positionTabMarker(list) {
  const active = list.querySelector('[aria-selected="true"]');
  const marker = list.querySelector('.tax-tab-marker');
  const tab = active.getBoundingClientRect();
  marker.style.width = tab.width + 'px';
  marker.style.left = (tab.left - list.getBoundingClientRect().left + list.scrollLeft) + 'px';
}
for (const tab of adminTabs) tab.onclick = () => showAdminSection(tab.getAttribute('aria-controls'));
for (const [list, tabs] of [[adminTablist, adminTabs], [deadlineTablist, deadlineTabs]]) {
  const observer = new ResizeObserver(() => positionTabMarker(list));
  observer.observe(list);
  for (const [index, tab] of tabs.entries()) {
    observer.observe(tab);
    tab.onkeydown = event => {
      const next = { ArrowLeft: (index + tabs.length - 1) % tabs.length,
        ArrowRight: (index + 1) % tabs.length, Home: 0, End: tabs.length - 1 }[event.key];
      if (next === undefined) return;
      event.preventDefault();
      tabs[next].click();
      tabs[next].focus();
    };
  }
}

function renderAdminCompanies() {
  const options = [{ value: '-1', label: 'Nueva empresa' },
    ...state.profiles.map((company, index) => ({ value: String(index), label: company.name }))];
  const picker = $('admin-company-picker');
  picker.innerHTML = configurationControls.render({
    key: 'adminCompany', kind: 'dropdown', label: 'Empresa', required: true,
    options, value: editing ? String(state.index) : '-1'
  }, 'admin-company');
}
$('admin-company-picker').addEventListener('input', () => {
  const index = Number($('editor').elements.adminCompany.value);
  if (index >= 0) state.index = index;
  edit(index >= 0);
});
$('admin-close').onclick = () => {
  if (savingState) return;
  if (host && admin) host.postMessage({ action: 'close' });
  else dialog.close();
};

const fileInput = $('tax-csv-file');
const dropzone = $('csv-dropzone');
const csvInventory = $('csv-files');
const csvMarker = csvInventory.querySelector('.csv-selection-marker');
const csvMarkerObserver = new ResizeObserver(() => positionInventoryMarker());
const csvSearch = $('csv-menu-search');
const csvSearchClear = $('csv-menu-clear');
csvSearch.oninput = () => renderCsvInventory(undefined, false);
csvSearchClear.onclick = () => {
  csvSearch.value = '';
  renderCsvInventory(undefined, false);
  csvSearch.focus({ preventScroll: true });
};
let selectedCsvId;
const csvOrigins = { system: 'Sistema', user: 'Usuario' };
const csvUserIcon = '<svg class="csv-user-icon" aria-hidden="true" viewBox="0 0 16 16" fill="none" stroke="currentColor" stroke-width="1.25"><circle cx="8" cy="5" r="2.5"/><path d="M3 14v-1a5 4 0 0 1 10 0v1"/></svg>';
const csvFilters = { system: $('csv-filter-system'), user: $('csv-filter-user') };
const expandedCsvOrigins = { system: true, user: true, ica: true };
for (const filter of Object.values(csvFilters)) filter.onchange = () => renderCsvInventory(undefined, false);
let fileSelection = 0;
let pendingImport;
let savingSelection;
let nativeDrop;
let scheduleQueue = Promise.resolve();
let pendingSchedule;
let savingState = false;
let scheduleRefreshNeeded = false;
showImportExample();

if (host) {
  const grip = document.querySelector(admin ? '.admin-heading [data-window-grip]' : 'main [data-window-grip]');
  let lastBounds;
  const reportGrip = () => {
    const { left, top, right, bottom, width, height } = grip.getBoundingClientRect();
    const bounds = width && height ? [left, top, right, bottom] : null;
    const signature = JSON.stringify(bounds);
    if (lastBounds === signature) return;
    lastBounds = signature;
    host.postMessage({ action: 'tax-window-drag-bounds', bounds });
  };
  new ResizeObserver(reportGrip).observe(grip);
  window.addEventListener('resize', reportGrip);
  document.addEventListener('scroll', reportGrip, true);
}

function reportDropBounds() {
  if (!host || !admin) return;
  const bounds = dropzone.getBoundingClientRect();
  const visible = bounds.width && bounds.height;
  host.postMessage({ action: 'tax-drop-bounds',
    bounds: visible ? [bounds.left, bounds.top, bounds.right, bounds.bottom] : null });
}
if (host && admin) {
  new ResizeObserver(reportDropBounds).observe(dropzone);
  document.addEventListener('scroll', reportDropBounds, true);
  window.addEventListener('resize', reportDropBounds);
}

function notice(container, tone, title, message, { showIcon = true } = {}) {
  const banner = document.createElement('div');
  banner.className = 'tax-alert';
  banner.dataset.tone = tone;
  banner.setAttribute('role', tone === 'error' ? 'alert' : 'status');
  if (showIcon) {
    const icon = document.createElement('span');
    icon.className = 'tax-alert-icon';
    icon.setAttribute('aria-hidden', 'true');
    icon.textContent = { error: '×', success: '✓', info: 'i' }[tone];
    banner.append(icon);
  }
  const content = document.createElement('div');
  const label = document.createElement('strong');
  label.textContent = title;
  const detail = document.createElement('p');
  detail.textContent = message;
  content.append(label, detail);
  banner.append(content);
  container.replaceChildren(banner);
}

function showImportExample() {
  $('csv-content-title').textContent = 'Ejemplo del formato CSV';
  $('preview-description').textContent = 'Las fechas son ilustrativas. Selecciona un archivo para ver tus datos.';
  renderImportPreview(exampleTaxRows, $('csv-preview'), true);
}

function showImportError(message) {
  showImportExample();
  notice($('csv-preview-error'), 'error', 'No se pudo cargar el contenido del archivo', message, { showIcon: false });
}

const adminToast = $('admin-toast');
const toastMessage = $('admin-toast-message');
const toastDuration = 6000;
let toastReturnFocus;
let toastRemaining;
let toastStarted;
let toastTimer;
let toastExit;

function resumeAdminToast() {
  if (adminToast.hidden || adminToast.hasAttribute('data-exiting') ||
      adminToast.matches(':hover, :focus-within') || toastTimer !== undefined) return;
  toastStarted = performance.now();
  toastTimer = setTimeout(dismissAdminToast, toastRemaining);
}

function pauseAdminToast() {
  if (toastTimer === undefined) return;
  clearTimeout(toastTimer);
  toastTimer = undefined;
  toastRemaining = Math.max(0, toastRemaining - (performance.now() - toastStarted));
}

function dismissAdminToast() {
  if (adminToast.hidden || adminToast.hasAttribute('data-exiting')) return;
  pauseAdminToast();
  if (adminToast.contains(document.activeElement)) {
    const focusTarget = toastReturnFocus.checkVisibility()
      ? toastReturnFocus : document.querySelector('.admin-nav [aria-selected="true"]');
    focusTarget.focus({ preventScroll: true });
  }
  const entering = adminToast.getAnimations().some(animation => animation.animationName === 'admin-toast-enter');
  if (entering) {
    // Keep the current frame when closing before the entrance finishes.
    const { opacity, transform } = getComputedStyle(adminToast);
    adminToast.style.opacity = opacity;
    adminToast.style.transform = transform;
  }
  adminToast.removeAttribute('data-entering');
  if (entering) adminToast.getBoundingClientRect();
  adminToast.setAttribute('data-exiting', '');
  if (entering) {
    adminToast.style.removeProperty('opacity');
    adminToast.style.removeProperty('transform');
  }
  if (matchMedia('(prefers-reduced-motion: reduce)').matches) {
    hideAdminToast();
    return;
  }
  const exit = Promise.allSettled(adminToast.getAnimations().map(animation => animation.finished));
  toastExit = exit;
  exit.then(() => {
    if (toastExit === exit) hideAdminToast();
  });
}

function hideAdminToast() {
  toastExit = undefined;
  adminToast.hidden = true;
  toastMessage.textContent = '';
}

function showAdminToast(title, message, returnFocus) {
  pauseAdminToast();
  toastExit = undefined;
  toastReturnFocus = returnFocus;
  if (adminToast.hidden) adminToast.setAttribute('data-entering', '');
  adminToast.removeAttribute('data-exiting');
  const heading = $('admin-toast-title');
  heading.textContent = title;
  heading.hidden = !title;
  $('admin-toast-detail').textContent = message;
  adminToast.hidden = false;
  toastMessage.textContent = title ? title + '. ' + message : message;
  toastRemaining = toastDuration;
  resumeAdminToast();
}

adminToast.onpointerenter = event => { if (event.pointerType !== 'touch') pauseAdminToast(); };
adminToast.onpointerleave = resumeAdminToast;
adminToast.addEventListener('focusin', pauseAdminToast);
adminToast.addEventListener('focusout', event => {
  if (!adminToast.contains(event.relatedTarget)) queueMicrotask(resumeAdminToast);
});
$('admin-toast-close').onclick = dismissAdminToast;

function beginTaxFile(name, keepSelection = false) {
  if (!keepSelection) selectInventoryOption(undefined);
  pendingImport = undefined;
  $('save-tax-csv').hidden = true;
  $('csv-status').replaceChildren();
  $('csv-preview-error').replaceChildren();
  $('csv-filename').hidden = !name;
  $('csv-filename').textContent = name ?? '';
  $('csv-filename').dataset.tooltip = name ?? '';
  if (name) {
    $('csv-content-title').textContent = 'Comprobando el archivo…';
    $('preview-description').textContent = '';
    clearImportPreview($('csv-preview'));
  } else showImportExample();
  return ++fileSelection;
}

function selectInventoryOption(id, animate = false) {
  selectedCsvId = id;
  for (const list of csvInventory.querySelectorAll('[role="listbox"]')) {
    const options = [...list.querySelectorAll('[role="option"]')];
    const tabStop = options.find(option => option.dataset.file === id) ?? options[0];
    for (const option of options) {
      option.setAttribute('aria-selected', String(option.dataset.file === id));
      option.tabIndex = option === tabStop ? 0 : -1;
    }
  }
  positionInventoryMarker(animate);
}

function positionInventoryMarker(animate = false) {
  const option = csvInventory.querySelector('[aria-selected="true"]:not([hidden] *)');
  if (!option?.getClientRects().length) {
    csvMarker.getAnimations().forEach(animation => animation.cancel());
    csvMarker.hidden = true;
    return;
  }
  const item = option.getBoundingClientRect();
  const list = csvInventory.getBoundingClientRect();
  const next = {
    left: (item.left - list.left - csvInventory.clientLeft + csvInventory.scrollLeft) + 'px',
    top: (item.top - list.top - csvInventory.clientTop + csvInventory.scrollTop) + 'px',
    width: item.width + 'px',
    height: item.height + 'px'
  };
  if (!csvMarker.hidden && Object.keys(next).every(key => next[key] === csvMarker.style[key])) return;
  // Read the on-screen marker before cancelling an interrupted move.
  const before = csvMarker.hidden ? null : csvMarker.getBoundingClientRect();
  const running = csvMarker.getAnimations();
  running.forEach(animation => animation.cancel());
  Object.assign(csvMarker.style, next);
  csvMarker.hidden = false;
  if (before && (animate || running.length) && !matchMedia('(prefers-reduced-motion: reduce)').matches) {
    const x = before.left - item.left;
    const y = before.top - item.top;
    csvMarker.animate([
      { transform: `translate(${x}px, ${y}px) scale(${before.width / item.width}, ${before.height / item.height})` },
      { transform: 'none' }
    ], { duration: 420, easing: 'cubic-bezier(.4, 0, .2, 1)' });
  }
}

function showSavedCsv(file) {
  if (file.error) {
    showImportError(file.error);
    return;
  }
  $('csv-preview-error').replaceChildren();
  $('csv-content-title').textContent = 'Contenido del archivo';
  $('preview-description').textContent = file.name + ' · ' + csvOrigins[file.origin];
  renderImportPreview(file.rows, $('csv-preview'));
}

function renderCsvInventory(savedId, refreshPreview = true) {
  const focused = csvInventory.contains(document.activeElement) ? document.activeElement : null;
  const focusedId = focused?.dataset.file;
  const previousScroll = csvInventory.scrollTop;
  const query = fold(csvSearch.value.trim());
  csvSearchClear.hidden = !csvSearch.value;
  const eligibleFiles = csvFiles.filter(file => csvFilters[file.origin === 'system' ? 'system' : 'user'].checked);
  const visibleFiles = eligibleFiles.filter(file => {
    const places = file.municipalities?.map(name => 'ICA ' + name) ?? [];
    return !query || fold([file.name, file.title, csvOrigins[file.origin], ...places].filter(Boolean).join(' ')).includes(query);
  });
  csvInventory.replaceChildren(csvMarker);
  const groups = {};
  function addGroup(origin, label, parent) {
    const group = document.createElement('div');
    group.className = 'csv-origin';
    group.setAttribute('role', 'group');
    group.setAttribute('aria-label', label);
    const title = document.createElement(query ? 'div' : 'button');
    title.id = 'csv-origin-' + origin;
    title.className = 'csv-origin-label';
    title.textContent = label;
    const list = document.createElement('div');
    const body = document.createElement('div');
    body.id = title.id + '-content';
    list.setAttribute('role', 'listbox');
    list.setAttribute('aria-labelledby', title.id);
    if (!query) {
      title.type = 'button';
      title.classList.add('csv-origin-toggle');
      title.insertAdjacentHTML('beforeend', '<svg aria-hidden="true" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2" stroke-linecap="round" stroke-linejoin="round"><path d="m6 9 6 6 6-6"/></svg>');
      title.setAttribute('aria-controls', body.id);
      const update = () => {
        body.hidden = !expandedCsvOrigins[origin];
        title.setAttribute('aria-expanded', String(expandedCsvOrigins[origin]));
      };
      title.onclick = () => {
        expandedCsvOrigins[origin] = !expandedCsvOrigins[origin];
        update();
        positionInventoryMarker();
      };
      update();
    }
    body.append(list);
    group.append(title, body);
    parent.append(group);
    const result = { body, list };
    groups[origin] = result;
    return result;
  }
  if (csvFilters.system.checked && (!query || visibleFiles.some(file => file.origin === 'system'))) {
    const system = addGroup('system', 'Sistema', csvInventory);
    if (visibleFiles.some(file => file.origin === 'system' && file.municipalities?.length))
      addGroup('ica', 'ICA', system.body);
  }
  if (csvFilters.user.checked && (!query || visibleFiles.some(file => file.origin !== 'system'))) {
    if (groups.system) {
      const divider = document.createElement('hr');
      divider.className = 'csv-origin-divider';
      csvInventory.append(divider);
    }
    addGroup('user', 'Usuario', csvInventory);
  }
  csvInventory.hidden = !Object.keys(groups).length;
  const noOrigins = !csvFilters.system.checked && !csvFilters.user.checked;
  $('csv-no-origins').hidden = !noOrigins;
  $('csv-no-results').hidden = noOrigins || !query || visibleFiles.length > 0;
  for (const file of visibleFiles) {
    const option = document.createElement('button');
    option.type = 'button';
    option.setAttribute('role', 'option');
    option.dataset.file = file.id;
    option.innerHTML = '<svg class="csv-file-icon" aria-hidden="true" viewBox="0 0 16 16" fill="none" stroke="currentColor" stroke-width="1.25"><path d="M4 2h5l3 3v9H4zm5 0v3h3M6 8h4m-4 3h4"/></svg>';
    const label = document.createElement('span');
    const filename = document.createElement('strong');
    filename.textContent = file.title ?? file.name;
    const detail = document.createElement('small');
    detail.textContent = file.error ?? (file.rows.length === 1 ? '1 vencimiento' : file.rows.length.toLocaleString('es-CO') + ' vencimientos');
    option.setAttribute('aria-label', filename.textContent + ', ' + csvOrigins[file.origin] + ', ' + detail.textContent);
    label.append(filename, detail);
    option.append(label);
    if (file.origin !== 'system') option.insertAdjacentHTML('beforeend', csvUserIcon);
    option.onclick = () => {
      if (selectedCsvId !== file.id) {
        beginTaxFile(undefined, true);
        fileInput.value = '';
        showSavedCsv(file);
        selectInventoryOption(file.id, true);
      }
    };
    const group = file.origin === 'system' ? (file.municipalities?.length ? 'ica' : 'system') : 'user';
    groups[group].list.append(option);
  }
  for (const { body, list } of Object.values(groups)) {
    if (list.querySelector('[role="option"]')) continue;
    list.hidden = true;
    if (body.querySelector('.csv-origin')) continue;
    const empty = document.createElement('p');
    empty.textContent = 'Sin calendarios';
    body.append(empty);
  }
  const selection = eligibleFiles.find(file => file.id === (savedId ?? selectedCsvId));
  if (selection) {
    if (refreshPreview) showSavedCsv(selection);
  } else if (selectedCsvId !== undefined) {
    $('csv-preview-error').replaceChildren();
    showImportExample();
  }
  selectInventoryOption(selection?.id);
  csvMarkerObserver.disconnect();
  csvMarkerObserver.observe(csvInventory);
  for (const { body, list } of Object.values(groups)) {
    csvMarkerObserver.observe(body);
    csvMarkerObserver.observe(list);
  }
  csvInventory.scrollTop = previousScroll;
  if (focused) {
    const options = [...csvInventory.querySelectorAll('[role="option"]')];
    const target = options.find(option => option.dataset.file === focusedId && !option.closest('[hidden]')) ??
      $(focused.id) ?? $('csv-filter-button');
    const list = target.closest('[role="listbox"]');
    if (list) for (const option of list.querySelectorAll('[role="option"]')) option.tabIndex = option === target ? 0 : -1;
    target.focus({ preventScroll: true });
  }
  if (savedId && selection) {
    const option = csvInventory.querySelector('[aria-selected="true"]');
    // Keep the saved file visible inside the inventory without scrolling the dialog.
    const file = option.getBoundingClientRect();
    const list = csvInventory.getBoundingClientRect();
    if (file.top < list.top) csvInventory.scrollTop += file.top - list.top;
    else if (file.bottom > list.bottom) csvInventory.scrollTop += file.bottom - list.bottom;
  }
}

csvInventory.addEventListener('keydown', event => {
  const list = event.target.closest('[role="listbox"]');
  if (!list) return;
  const options = [...list.querySelectorAll('[role="option"]')];
  const index = options.indexOf(event.target);
  if (index === -1) return;
  const next = { ArrowUp: index - 1, ArrowDown: index + 1, Home: 0, End: options.length - 1 }[event.key];
  if (next === undefined) return;
  event.preventDefault();
  const option = options[Math.max(0, Math.min(next, options.length - 1))];
  for (const item of options) item.tabIndex = item === option ? 0 : -1;
  option.focus();
});

async function finishTaxFile(name, read, selection) {
  try {
    if (municipalityLoadFailed) throw new Error('No se pudo cargar el catálogo municipal.');
    const csv = await read();
    if (selection !== fileSelection) return;
    const rows = validateTaxCsv(csv);
    renderImportPreview(rows, $('csv-preview'));
    pendingImport = { name, csv };
    $('csv-content-title').textContent = 'Contenido del archivo';
    $('preview-description').textContent = name + ' · ' + (rows.length === 1 ? '1 vencimiento listo' :
      rows.length.toLocaleString('es-CO') + ' vencimientos listos') + ' para revisar.';
    $('save-tax-csv').hidden = !host;
  } catch (error) {
    if (selection === fileSelection) showImportError(error.message);
  }
}

function chooseTaxFile(file) {
  const selection = beginTaxFile(file?.name);
  if (!file) return;
  return finishTaxFile(file.name, async () => {
    if (!/\.csv$/i.test(file.name)) throw new Error('Elige un archivo con extensión .csv.');
    if (file.size > 250000) throw new Error('El CSV supera el límite de 250 KB.');
    try { return new TextDecoder('utf-8', { fatal: true }).decode(await file.arrayBuffer()); }
    catch { throw new Error('El archivo debe estar codificado en UTF-8.'); }
  }, selection);
}
fileInput.onchange = () => chooseTaxFile(fileInput.files[0]);
dropzone.ondragover = event => {
  if (!event.dataTransfer.types.includes('Files')) return;
  event.preventDefault();
  event.dataTransfer.dropEffect = 'copy';
  dropzone.dataset.dragging = '';
};
dropzone.ondragleave = event => {
  if (!dropzone.contains(event.relatedTarget)) delete dropzone.dataset.dragging;
};
dropzone.ondrop = event => {
  event.preventDefault();
  delete dropzone.dataset.dragging;
  if (event.dataTransfer.files.length === 1) chooseTaxFile(event.dataTransfer.files[0]);
  else if (event.dataTransfer.files.length) {
    beginTaxFile('Archivos seleccionados');
    showImportError('Suelta un solo archivo CSV.');
  }
};

$('save-tax-csv').onclick = () => {
  if (!pendingImport || !host || savingSelection !== undefined) return;
  try {
    validateTaxCsv(pendingImport.csv);
  } catch (error) {
    showImportError(error.message);
    return;
  }
  savingSelection = fileSelection;
  $('csv-status').replaceChildren();
  $('save-tax-csv').disabled = true;
  host.postMessage({ action: 'save-tax-csv', ...pendingImport });
};
host?.addEventListener('message', async ({ data }) => {
  if (data.type === 'tax-schedule-result') {
    if (pendingSchedule && pendingSchedule.id === data.id) pendingSchedule.finish(data.error);
    return;
  }
  if (data.type === 'tax-drop-start') {
    nativeDrop = { sequence: data.sequence, selection: beginTaxFile('Archivo arrastrado') };
    return;
  }
  if (data.type === 'tax-drop-file') {
    if (nativeDrop?.sequence !== data.sequence || nativeDrop.selection !== fileSelection) return;
    if (data.error) showImportError(data.error);
    else {
      $('csv-filename').textContent = data.name;
      $('csv-filename').dataset.tooltip = data.name;
      await finishTaxFile(data.name, async () => data.csv, nativeDrop.selection);
    }
    return;
  }
  if (data.type === 'tax-error') {
    savingSelection = undefined;
    $('save-tax-csv').disabled = false;
    notice($('csv-status'), 'error', 'No se pudo completar la operación', data.message);
    return;
  }
  if (data.type === 'tax-panel-activity') {
    panelActive = data.active;
    if (panelActive) sync().catch(reportScheduleError);
    return;
  }
  if (data.type === 'tax-csv-error') {
    inventoryError = data.message;
    if (admin) {
      notice($('error'), 'error', 'No se pudieron cargar los calendarios', inventoryError);
      notice($('csv-status'), 'error', 'No se pudieron cargar los calendarios', inventoryError);
      renderMunicipalResults();
    } else render();
    return;
  }
  if (data.type !== 'tax-csv') return;
  if (inventoryError && admin) {
    $('error').replaceChildren();
    $('csv-status').replaceChildren();
  }
  inventoryError = '';
  const firstLoad = municipalityLoadFailed;
  setImportedCalendars(data.files, data.systemFiles);
  importedDataReady = true;
  const savedFile = data.savedName && csvFiles.find(file => file.id === 'user:' + data.savedName && !file.error);
  const selectSaved = savedFile && savingSelection === fileSelection;
  if (selectSaved) {
    beginTaxFile();
    fileInput.value = '';
    csvFilters.user.checked = true;
    expandedCsvOrigins.user = true;
    csvSearch.value = '';
  }
  if (admin) renderCsvInventory(selectSaved ? savedFile.id : undefined);
  if (data.savedName) {
    savingSelection = undefined;
    $('save-tax-csv').disabled = false;
    if (savedFile && dialog.open)
      showAdminToast('Calendario importado', savedFile.name + ' se guardó en la carpeta de datos.', $('csv-filter-button'));
  }
  render();
  if (!admin) host.postMessage({ action: 'tax-inventory-rendered' });
  if (savingState) scheduleRefreshNeeded = true;
  else {
    const migrating = state.refreshCompanyIds;
    const saved = migrating ? JSON.stringify(state) : null;
    sync(state, data.refreshSchedule || migrating).then(() => {
      if (migrating && !municipalityLoadFailed && localStorage.getItem(key) === saved) {
        delete state.refreshCompanyIds;
        localStorage.setItem(key, JSON.stringify(state));
      }
    }).catch(reportScheduleError);
  }
  refreshSystemControls(firstLoad);
});

async function loadStandaloneSystem() {
  // A standalone browser can fetch the catalog, but only the native host enumerates local folders.
  let catalogue;
  try {
    const response = await fetch('../../Widgets/assets/data/CalendarioTributario/' + systemCatalogue);
    if (response.ok) catalogue = await response.text();
  } catch {
    // The existing catalog error state is rendered below.
  }
  setImportedCalendars([], [{ name: systemCatalogue, csv: catalogue }]);
  importedDataReady = true;
  renderCsvInventory();
  render();
  refreshSystemControls(true);
}
window.addEventListener('storage', event => {
  if (event.key !== key || !event.newValue || admin) return;
  Object.assign(state, JSON.parse(event.newValue));
  reset();
});

function reset() {
  month = monthOf(today());
  day = '';
  browse = false;
  historyMode = false;
  $('search').value = '';
  render();
}
// The read-only preload can render without publishing an agenda. The native scheduler consumes committed snapshots.
function sync(nextState = state, refreshSchedule = false) {
  if (!host || (!admin && !panelActive && !refreshSchedule) || !importedDataReady || municipalityLoadFailed) return Promise.resolve();
  // The background reader never needs the full NIT.
  const json = JSON.stringify(nextState.profiles.flatMap((c, i) =>
      events(c)
        .filter((e) => !e.done)
        .map((e) => ({
          key: e.key,
          companyId: c.companyId,
          date: e.date,
          name: e.code ? e.name + ' · ' + e.source : e.name,
          alias: c.name,
          end: c.end,
          lead: c.lead,
          active: i === nextState.index,
        }))));
  if (json.length > 32 * 1024 * 1024)
    return Promise.reject(new Error('La agenda supera el tamaño admitido. Reduce los calendarios de la empresa.'));
  const operation = scheduleQueue.then(() => new Promise((resolve, reject) => {
    const id = crypto.randomUUID();
    const timer = setTimeout(() => finish('Desk Bars no confirmó el guardado de la agenda.'), 30000);
    function finish(error) {
      clearTimeout(timer);
      pendingSchedule = undefined;
      if (error) reject(new Error(error));
      else resolve();
    }
    pendingSchedule = { id, finish };
    try {
      host.postMessage({ action: 'schedule-start', id, length: json.length });
      for (let offset = 0; offset < json.length;) {
        let end = Math.min(offset + 128 * 1024, json.length);
        if (end < json.length && /[\uD800-\uDBFF]/u.test(json[end - 1])) end--;
        host.postMessage({ action: 'schedule-part', id, offset, part: json.slice(offset, end) });
        offset = end;
      }
      host.postMessage({ action: 'schedule-end', id });
    } catch (error) {
      finish(error.message);
    }
  }));
  scheduleQueue = operation.catch(() => {});
  return operation;
}
function reportScheduleError(error) {
  const target = admin && !$('csv-section').hidden ? 'csv-status' : dialog.open ? 'error' : 'calendar-feedback';
  notice($(target), 'error', 'No se pudo guardar la agenda', error.message);
}
// Companies live in this WebView profile. Restore the previous value if the native agenda cannot be committed.
async function commitState(nextState, { selectionOnly = false } = {}) {
  if (savingState) return false;
  savingState = true;
  try {
    if (host && !selectionOnly && (!importedDataReady || municipalityLoadFailed))
      throw new Error('Espera a que se carguen los calendarios para guardar.');
    const before = localStorage.getItem(key);
    const next = JSON.stringify(nextState);
    localStorage.setItem(key, next);
    try {
      await sync(nextState);
    } catch (error) {
      if (localStorage.getItem(key) === next) {
        if (before === null) localStorage.removeItem(key);
        else localStorage.setItem(key, before);
      }
      throw error;
    }
    Object.assign(state, nextState);
    return true;
  } catch (error) {
    reportScheduleError(error);
    return false;
  } finally {
    savingState = false;
    if (scheduleRefreshNeeded) {
      scheduleRefreshNeeded = false;
      sync().catch(reportScheduleError);
    }
  }
}
function escapeCalendarText(value) {
  return String(value).replace(/[&<>"']/g, character =>
    ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;' })[character]);
}
let calendarCompanySignature;
function renderCalendarCompanies() {
  const options = state.profiles.map((company, index) => ({
    value: String(index), label: company.name + ' · NIT ••••' + company.end
  }));
  const value = String(state.index);
  const signature = JSON.stringify([options, value]);
  if (signature === calendarCompanySignature) return;
  calendarCompanySignature = signature;
  const picker = $('company-picker');
  picker.innerHTML = configurationControls.render({
    key: 'calendarCompany', kind: 'dropdown', label: 'Empresa', required: true,
    options, value: options.length ? value : '', placeholder: 'Sin empresas configuradas'
  }, 'calendar-company');
  picker.querySelector('[data-config-picker]').disabled = !options.length;
}

let feedbackTimer;
function requestDeadlineChange(company, due, trigger) {
  const panel = $('deadline-confirm');
  const action = due.done ? 'Reabrir vencimiento' : 'Marcar como cumplido';
  $('deadline-confirm-title').textContent = action;
  $('deadline-confirm-message').textContent = due.name + ' · ' + due.date.split('-').reverse().join('/') +
    (due.done ? '. Volverá a aparecer entre los pendientes.' :
      '. Se moverá al historial y se detendrán sus recordatorios. Esta marca es solo para tu control.');
  $('deadline-apply').textContent = due.done ? 'Volver a pendiente' : 'Marcar cumplido';
  $('deadline-cancel').onclick = () => { panel.hidePopover(); trigger.focus(); };
  $('deadline-apply').onclick = async () => {
    panel.hidePopover();
    const done = due.done ? company.done.filter(key => key !== due.key) : [...company.done, due.key];
    const profiles = state.profiles.map(item => item === company ? { ...item, done } : item);
    if (!await commitState({ ...state, profiles })) return;
    const scroll = $('list').scrollTop;
    render();
    $('list').scrollTop = scroll;
    (historyMode ? $('history') : $('upcoming')).focus({ preventScroll: true });
    const feedback = $('calendar-feedback');
    clearTimeout(feedbackTimer);
    notice(feedback, 'success', due.done ? 'Vencimiento pendiente' : 'Vencimiento cumplido',
      due.name + (due.done ? ' volvió a pendientes.' : ' quedó marcado como cumplido.'));
    feedbackTimer = setTimeout(() => { feedback.textContent = ''; }, 4200);
  };
  panel.showPopover({ source: trigger });
  const anchor = trigger.getBoundingClientRect();
  panel.style.left = Math.max(10, Math.min(anchor.right - panel.offsetWidth, innerWidth - panel.offsetWidth - 10)) + 'px';
  panel.style.top = (anchor.bottom + panel.offsetHeight + 10 < innerHeight
    ? anchor.bottom + 6 : Math.max(10, anchor.top - panel.offsetHeight - 6)) + 'px';
  $('deadline-cancel').focus({ preventScroll: true });
}

function calendarDot(type) {
  const dot = document.createElement('i');
  dot.className = 'event-dot';
  dot.dataset.calendar = type;
  dot.setAttribute('aria-hidden', 'true');
  return dot;
}

function deadlineTitle(event) {
  return event.calendar === 'ICA'
    ? municipalityData.get(event.code).name + ' - ' + event.name
    : nationalCalendarTitles[event.calendar];
}

function render() {
  const c = profile(),
    all = c && importedDataReady ? events(c) : [],
    now = today();
  renderCalendarCompanies();
  $('calendar-types').replaceChildren(...selectedCalendarTypes(c).map(type => {
    const item = document.createElement('li');
    item.append(calendarDot(type), type);
    return item;
  }));
  const [y, m] = month.split('-').map(Number);
  const caption = monthNames[m - 1] + ' ' + y;
  if ($('month').textContent !== caption) $('month').textContent = caption;
  const start = new Date(month + '-01T00:00Z');
  const offset = (start.getUTCDay() + 6) % 7;
  const focusedDay = $('grid').contains(document.activeElement) ? document.activeElement.dataset.date : undefined;
  const eventsByDate = new Map();
  for (const event of all) {
    if (!eventsByDate.has(event.date)) eventsByDate.set(event.date, []);
    eventsByDate.get(event.date).push(event);
  }
  $('grid').innerHTML = 'Lu Ma Mi Ju Vi Sá Do'
    .split(' ')
    .map((x) => '<span>' + x + '</span>')
    .join('');
  for (let i = 0; i < 42; i++) {
    const date = iso(new Date(Date.UTC(y, m - 1, i - offset + 1)));
    const hits = eventsByDate.get(date) ?? [];
    const btn = document.createElement('button');
    btn.type = 'button';
    btn.dataset.date = date;
    btn.className = [
      date === now ? 'now' : '',
      monthOf(date) !== month ? 'dim' : '',
      day === date ? 'picked' : '',
    ].join(' ');
    btn.setAttribute('aria-label', [date, ...hits.map(e => e.name)].join(' · '));
    btn.setAttribute('aria-pressed', String(day === date));
    if (date === now) btn.setAttribute('aria-current', 'date');
    if (hits.length) btn.dataset.tooltip = hits.map(e => e.name).join('\n');
    btn.textContent = Number(date.slice(-2));
    if (hits.length) {
      const present = new Set(hits.map(event => event.calendar));
      const types = calendarTypes.filter(type => present.has(type));
      const markers = document.createElement('span');
      markers.className = 'date-markers';
      markers.append(...types.map(calendarDot));
      btn.setAttribute('aria-description', types.join(', '));
      btn.append(markers);
    }
    btn.onclick = () => {
      day = day === date ? '' : date;
      month = monthOf(date);
      browse = true;
      historyMode = false;
      $('search').value = '';
      render();
      $('grid').querySelector('[data-date="' + date + '"]')?.focus({ preventScroll: true });
    };
    $('grid').append(btn);
    if (date === focusedDay) btn.focus({ preventScroll: true });
  }
  const query = fold($('search').value.trim());
  $('deadline-search-clear').hidden = !$('search').value;
  const list = all.filter((e) =>
    query
      ? fold([deadlineTitle(e), e.name, e.period, e.source, e.date, ...[...e.origins].map(origin => csvOrigins[origin])].join(' ')).includes(query)
      : historyMode
        ? e.date < now || e.done
        : day
          ? e.date === day
          : browse
            ? monthOf(e.date) === month
            : e.date >= now && !e.done,
  );
  $('heading').textContent = query
    ? (importedDataReady ? 'Resultados · ' + list.length : 'Resultados')
    : historyMode
      ? 'Historial'
      : day
        ? day.split('-').reverse().join('/')
        : browse
          ? 'Vencimientos del mes'
          : 'Próximos vencimientos';
  const activeTab = historyMode ? 'history' : 'upcoming';
  for (const tab of deadlineTabs) {
    tab.setAttribute('aria-selected', String(tab.id === activeTab));
    tab.tabIndex = tab.id === activeTab ? 0 : -1;
  }
  $('list').setAttribute('aria-labelledby', activeTab);
  positionTabMarker(deadlineTablist);
  $('view-help').textContent = inventoryError && importedDataReady ? 'No se pudieron actualizar los calendarios.' : query
    ? 'Coincidencias en todos los calendarios de la empresa.'
    : historyMode ? 'Vencidos y marcados como cumplidos.'
      : browse ? 'Fechas del mes o día seleccionado.' : 'Fechas pendientes desde hoy.';
  const listElement = $('list');
  listElement.replaceChildren();
  if (!importedDataReady) {
    if (!inventoryError) {
      listElement.append($('agenda-loading').content.cloneNode(true));
      return;
    }
    const message = document.createElement('p');
    message.setAttribute('role', 'status');
    message.textContent = 'No se pudieron cargar los calendarios. ' + inventoryError;
    listElement.append(message);
    if (host) {
      const retry = document.createElement('button');
      retry.type = 'button';
      retry.className = 'ghost';
      retry.textContent = 'Reintentar';
      retry.onclick = () => {
        inventoryError = '';
        render();
        $(activeTab).focus({ preventScroll: true });
        host.postMessage({ action: 'read-tax-csv' });
      };
      listElement.append(retry);
    }
    return;
  }
  if (historyMode && !query) list.reverse();
  for (const e of list) {
    const title = deadlineTitle(e);
    const detail = [e.source, e.calendar !== 'ICA' && e.name !== title ? e.name : null, e.period,
      ...[...e.origins].map(origin => csvOrigins[origin])];
    const diff = (Date.parse(e.date) - Date.parse(now)) / 86400000;
    const row = document.createElement('article');
    row.className = 'card';
    const when = e.done
      ? 'Cumplido'
      : diff < 0
        ? 'Vencido'
        : diff === 0
          ? 'Hoy'
          : diff === 1
            ? 'Mañana'
            : 'En ' + diff + ' días';
    const tone = e.done ? 'success' : diff < 0 ? 'error' : diff <= 3 ? 'warning' : 'neutral';
    row.innerHTML =
      '<strong>' +
      e.date.slice(-2) +
      '<small>' +
      monthNames[Number(e.date.slice(5, 7)) - 1].slice(0, 3) +
      '</small></strong><div><b>' +
      escapeCalendarText(title) +
      '</b><small>' +
      escapeCalendarText(detail.filter(Boolean).join(' · ')) +
      '</small></div><span class="badge" data-tone="' + tone + '">' +
      when +
      '</span>';
    const action = document.createElement('button');
    action.type = 'button';
    action.className = 'deadline-action icon-button';
    action.toggleAttribute('data-done', e.done);
    if (!e.done) action.textContent = '○';
    action.setAttribute('aria-haspopup', 'dialog');
    action.setAttribute('aria-label', (e.done ? 'Reabrir ' : 'Marcar como cumplido: ') + title);
    action.dataset.tooltip = e.done ? 'Volver a marcar como pendiente' : 'Marcar como cumplido';
    action.onclick = () => requestDeadlineChange(c, e, action);
    row.append(action);
    $('list').append(row);
  }
  if (!list.length) {
    const message = document.createElement('p');
    message.textContent = !c
      ? 'Agrega una empresa para ver sus vencimientos.'
      : !c.ids.length
        ? 'Elige las obligaciones de esta empresa en Configuración.'
        : historyMode ? 'Aún no hay vencimientos pasados o marcados como cumplidos.'
          : 'Sin vencimientos en esta vista. Prueba otra fecha o búsqueda.';
    $('list').append(message);
  }
}
function describeAlert() {
  const days = Number($('editor').elements.lead.value);
  $('help').textContent = host
    ? (days < 0 ? 'Sin avisos para esta empresa.' : 'Aviso diario mientras el widget esté activo.')
    : 'Los avisos de Windows están disponibles en Desk Bars.';
}
const alertChoices = [
  ['-1', 'Desactivadas'], ['0', 'El día del vencimiento'],
  ['1', 'Desde 1 día antes'], ['3', 'Desde 3 días antes'],
  ['7', 'Desde 7 días antes'], ['15', 'Desde 15 días antes']
].map(([value, label]) => ({ value, label }));
$('alert-settings').addEventListener('input', describeAlert);
document.addEventListener('keydown', event => {
  if (event.key === 'Escape' && host && !savingState && !event.defaultPrevented && !companyRemoval.open &&
      !document.querySelector('#deadline-confirm:popover-open, #csv-format-help:popover-open, #csv-filter-popover:popover-open, #municipal-popover:popover-open') &&
      (admin || !dialog.open))
    host.postMessage({ action: 'close' });
});

function obligationChoice(id, caption, checked) {
  const input = document.createElement('input');
  input.type = 'checkbox';
  input.value = id;
  input.checked = checked;
  const label = document.createElement('label');
  label.append(input, caption);
  return label;
}

let municipalSelection = new Map();
const addedMunicipalities = new Set();
let nationalSelection = new Set();
const municipalSearch = $('municipal-search');
const municipalPicker = $('municipal-picker');
const municipalPopover = $('municipal-popover');
const municipalResults = $('municipal-results');
const municipalMore = $('municipal-more');
const municipalClear = $('municipal-clear');
let municipalLimit = 12;
let municipalActiveIndex = -1;

function municipalSelectionIssue(groups, selected) {
  if (groups.some(([, choices]) => choices.filter(([id]) => selected.has(id)).length > 1))
    return 'Deja marcada como máximo una obligación por grupo.';
  if (!groups.some(([, choices]) => choices.some(([id]) => selected.has(id))))
    return 'Marca al menos una obligación disponible para este municipio.';
  return '';
}

function renderSelectedMunicipalities() {
  const container = $('selected-municipalities');
  container.replaceChildren();
  $('selected-title').textContent = 'Municipios elegidos · ' + municipalSelection.size;
  if (!municipalSelection.size) {
    const hint = document.createElement('p');
    hint.textContent = 'Agrega los municipios donde la empresa presenta ICA.';
    container.append(hint);
  }
  for (const [code, selected] of municipalSelection) {
    const location = municipalityData.get(code);
    const name = location?.name ?? code;
    const row = document.createElement('div');
    row.className = 'selected-municipality';
    row.id = 'selected-municipality-' + code;
    const summary = document.createElement('div');
    summary.className = 'municipal-summary';
    const heading = document.createElement('div');
    heading.className = 'municipal-heading';
    const title = document.createElement('strong');
    title.textContent = name;
    heading.append(title);
    summary.append(heading);
    const remove = document.createElement('button');
    remove.type = 'button';
    remove.className = 'icon-button';
    remove.textContent = '×';
    remove.setAttribute('aria-label', 'Quitar ' + name);
    remove.onclick = () => {
      municipalSelection.delete(code);
      addedMunicipalities.delete(code);
      renderSelectedMunicipalities();
      renderMunicipalResults();
      municipalPicker.focus({ preventScroll: true });
    };
    row.append(summary, remove);
    const coverage = coverageFor(code);
    const status = document.createElement('p');
    status.className = 'municipal-dates';
    status.textContent = coverage.years.length
      ? 'Vence en ' + coverage.years.join(', ')
      : 'Calendario pendiente. Aún no hay fechas cargadas para ' + name + '.';
    summary.append(status);
    if (coverage.choices.length) {
      const origins = document.createElement('div');
      origins.className = 'municipal-origins';
      for (const origin of coverage.origins) {
        const badge = document.createElement('span');
        badge.className = 'tax-badge';
        badge.dataset.origin = origin;
        badge.textContent = csvOrigins[origin];
        origins.append(badge);
      }
      heading.append(origins);
      const choices = document.createElement('div');
      choices.className = 'municipal-calendars';
      choices.setAttribute('role', 'group');
      choices.setAttribute('aria-label', 'Calendarios ICA de ' + name);
      const groups = obligationChoiceGroups(coverage.choices);
      const hint = document.createElement('p');
      hint.id = row.id + '-hint';
      hint.setAttribute('role', 'status');
      choices.append(hint);
      function updateHint() {
        hint.textContent = municipalSelectionIssue(groups, selected);
        hint.hidden = !hint.textContent;
        choices.setAttribute('aria-describedby', 'municipal-choice-instructions' + (hint.hidden ? '' : ' ' + hint.id));
      }
      updateHint();
      for (const [group, options] of groups) {
        const labels = options.map(([id, caption]) => obligationChoice(id, caption, selected.has(id)));
        const fieldset = document.createElement('fieldset');
        const legend = document.createElement('legend');
        legend.textContent = group;
        fieldset.append(legend, ...labels);
        choices.append(fieldset);
      }
      choices.addEventListener('click', event => {
        if (event.target instanceof HTMLInputElement && !event.target.checked && !choices.querySelector('input:checked'))
          event.preventDefault();
      });
      choices.addEventListener('change', ({ target }) => {
        if (target.checked) {
          const group = obligationSections.get(target.value);
          for (const previous of choices.querySelectorAll('input:checked')) {
            if (previous !== target && obligationSections.get(previous.value) === group) {
              previous.checked = false;
              selected.delete(previous.value);
            }
          }
          selected.add(target.value);
        } else selected.delete(target.value);
        updateHint();
      });
      row.append(choices);
    } else {
      const guide = document.createElement('button');
      guide.type = 'button';
      guide.className = 'csv-guide ghost';
      guide.textContent = 'Cómo cargar el CSV';
      guide.onclick = () => showAdminSection('csv-section');
      row.append(guide);
    }
    container.append(row);
  }
}

function renderMunicipalResults() {
  const status = $('municipal-status');
  municipalResults.replaceChildren();
  municipalSearch.removeAttribute('aria-activedescendant');
  municipalActiveIndex = -1;
  municipalMore.hidden = true;
  municipalClear.hidden = !municipalSearch.value;
  if (municipalityLoadFailed) {
    status.textContent = importedDataReady || inventoryError ? 'No se pudo cargar el catálogo.' : 'Cargando catálogo municipal…';
    return;
  }
  const terms = fold(municipalSearch.value.trim()).split(/\s+/).filter(Boolean);
  const matches = [...municipalityData.values()].filter(({ code, name, department }) => {
    if (!municipalCoverage.has(code) || municipalSelection.has(code)) return false;
    const text = fold([name, department, code].join(' '));
    return terms.every(term => text.includes(term));
  });
  for (const { code, name, department } of matches.slice(0, municipalLimit)) {
    const add = document.createElement('button');
    add.type = 'button';
    add.id = 'municipal-option-' + code;
    add.className = 'position-option';
    add.setAttribute('role', 'option');
    add.setAttribute('aria-selected', 'false');
    add.tabIndex = -1;
    const title = document.createElement('strong');
    title.textContent = name;
    const detail = document.createElement('small');
    const coverage = coverageFor(code);
    const [, firstGroup] = obligationChoiceGroups(coverage.choices)[0];
    const [firstObligation] = firstGroup[0];
    detail.textContent = [department, code, coverage.years.join(', ')].join(' · ');
    const label = document.createElement('span');
    label.append(title, detail);
    add.append(label);
    if (coverage.origins.has('user')) {
      add.setAttribute('aria-description', 'Incluye calendarios ICA de usuario');
      add.insertAdjacentHTML('beforeend', csvUserIcon);
    }
    add.onclick = () => {
      municipalSelection.set(code, new Set([firstObligation]));
      addedMunicipalities.add(code);
      municipalPopover.hidePopover();
      renderSelectedMunicipalities();
      municipalPicker.focus({ preventScroll: true });
    };
    municipalResults.append(add);
  }
  status.textContent = matches.length
    ? matches.length.toLocaleString('es-CO') + (matches.length === 1 ? ' disponible' : ' disponibles')
    : 'Sin coincidencias entre los municipios disponibles para agregar.';
  municipalMore.hidden = matches.length <= municipalLimit;
}

function activateMunicipality(index) {
  const options = municipalResults.children;
  if (!options.length) return;
  if (index === options.length && !municipalMore.hidden) {
    municipalLimit += 24;
    renderMunicipalResults();
  }
  municipalActiveIndex = Math.max(0, Math.min(index, options.length - 1));
  const active = options[municipalActiveIndex];
  for (const option of options) option.classList.toggle('municipal-active', option === active);
  municipalSearch.setAttribute('aria-activedescendant', active.id);
  const row = active.getBoundingClientRect();
  const list = municipalResults.getBoundingClientRect();
  if (row.top < list.top) municipalResults.scrollTop += row.top - list.top;
  if (row.bottom > list.bottom) municipalResults.scrollTop += row.bottom - list.bottom;
}
municipalPopover.addEventListener('beforetoggle', event => {
  municipalPicker.setAttribute('aria-expanded', String(event.newState === 'open'));
  if (event.newState !== 'open') return;
  municipalSearch.value = '';
  municipalLimit = 12;
  renderMunicipalResults();
  municipalResults.scrollTop = 0;
});
municipalPopover.addEventListener('keydown', event => {
  if (event.key !== 'Escape' || event.isComposing) return;
  event.preventDefault();
  municipalPopover.hidePopover();
  municipalPicker.focus({ preventScroll: true });
});
municipalMore.onclick = () => {
  activateMunicipality(municipalResults.children.length);
  municipalSearch.focus({ preventScroll: true });
};
municipalSearch.addEventListener('input', () => {
  municipalLimit = 12;
  renderMunicipalResults();
  municipalResults.scrollTop = 0;
});
municipalClear.onclick = () => {
  municipalSearch.value = '';
  municipalSearch.dispatchEvent(new Event('input'));
  municipalSearch.focus({ preventScroll: true });
};
municipalSearch.addEventListener('keydown', event => {
  if (event.isComposing) return;
  if (event.key === 'ArrowDown' || event.key === 'ArrowUp') {
    event.preventDefault();
    activateMunicipality(municipalActiveIndex + (event.key === 'ArrowDown' ? 1 : -1));
  }
  if (event.key === 'Enter') {
    event.preventDefault();
    municipalResults.children[Math.max(0, municipalActiveIndex)]?.click();
  }
});

function renderMunicipalities(company) {
  addedMunicipalities.clear();
  municipalSelection = new Map(company.municipalities.map(code => [
    code, new Set(company.ids.filter(id => obligationScope(id) === code))
  ]));
  if (municipalPopover.matches(':popover-open')) municipalPopover.hidePopover();
  renderSelectedMunicipalities();
  renderMunicipalResults();
}

function renderNationalDropdown(type, choices, legend) {
  let selected = new Set(choices.filter(([id]) => nationalSelection.has(id) && requirementsMet(id, nationalSelection))
    .map(([id]) => id));
  const transactional = type === 'IVA' || choices.some(([id]) => nationalRequirements.has(id));
  const multiple = obligationChoiceGroups(choices).length > 1;
  const placeholder = 'Elegir obligación';
  const key = 'national-' + type;
  const row = document.createElement('div');
  row.className = 'national-dropdown';
  row.innerHTML = configurationControls.render({
    key, kind: 'dropdown', label: type, required: true, placeholder,
    options: choices.map(([value, label]) => ({ value, label })),
    value: '',
  }, key);

  const fieldLabel = row.querySelector('.field-label');
  const activation = obligationChoice(key, type, selected.size > 0);
  activation.id = fieldLabel.id;
  legend.replaceChildren(activation);
  fieldLabel.remove();
  const checkbox = activation.querySelector('input');
  const trigger = row.querySelector('[data-config-picker]');
  const panel = row.querySelector('.config-picker-panel');
  const error = row.querySelector('.widget-config-error');
  const caption = trigger.querySelector('.config-picker-value');
  const options = [...panel.querySelectorAll('[data-dropdown-value]')];
  checkbox.setAttribute('aria-controls', trigger.id);
  panel.setAttribute('popover', 'manual');
  if (transactional) {
    const list = document.createElement('div');
    list.className = 'national-choice-list';
    list.setAttribute('role', 'listbox');
    list.setAttribute('aria-labelledby', activation.id);
    if (multiple) list.setAttribute('aria-multiselectable', 'true');
    const ordered = new Set();
    function appendOption(option) {
      if (ordered.has(option)) return;
      ordered.add(option);
      list.append(option);
      for (const child of options) {
        if (nationalRequirements.get(child.dataset.dropdownValue) === option.dataset.dropdownValue) appendOption(child);
      }
    }
    for (const option of options.filter(option => !nationalRequirements.has(option.dataset.dropdownValue))) appendOption(option);
    for (const option of options) appendOption(option);

    panel.classList.add('national-choice-panel');
    if (type === 'IVA') panel.classList.add('iva-choice-panel');
    panel.setAttribute('data-confirm-choices', '');
    panel.setAttribute('role', 'dialog');
    trigger.setAttribute('aria-haspopup', 'dialog');
    const footer = document.createElement('div');
    footer.className = 'national-choice-footer';
    footer.innerHTML = '<button type="button">Cancelar</button><button type="button" class="primary">Aplicar</button>';
    panel.append(list, footer);
    const [cancel, apply] = footer.children;
    let draft = new Set();

    function renderDraft() {
      for (const option of options) {
        const id = option.dataset.dropdownValue;
        const parent = nationalRequirements.get(id);
        option.classList.toggle('dependent-choice', Boolean(parent));
        option.disabled = !requirementsMet(id, draft);
        option.setAttribute('aria-disabled', String(option.disabled));
        option.setAttribute('aria-selected', String(draft.has(id)));
      }
      apply.disabled = draft.size === 0 || new Set([...draft].map(id => obligationSections.get(id))).size < draft.size;
    }
    trigger.addEventListener('widgetpickeropen', () => {
      draft = new Set(selected);
      renderDraft();
    });
    trigger.addEventListener('widgetchoice', ({ detail: id }) => {
      const section = obligationSections.get(id);
      const previous = [...draft].filter(choice => obligationSections.get(choice) === section);
      for (const choice of previous) draft.delete(choice);
      if (!multiple || previous.length !== 1 || previous[0] !== id) draft.add(id);
      draft = new Set([...draft].filter(choice => requirementsMet(choice, draft)));
      renderDraft();
    });
    cancel.onclick = () => configurationControls.dismiss(trigger);
    apply.onclick = () => {
      selected = draft;
      updateSelection();
      configurationControls.dismiss(trigger);
    };
  }

  function updateSelection() {
    trigger.disabled = !checkbox.checked;
    const active = choices.filter(([id]) => checkbox.checked && selected.has(id));
    const conflict = new Set(active.map(([id]) => obligationSections.get(id))).size < active.length;
    for (const [id] of choices) nationalSelection.delete(id);
    for (const [id] of active) nationalSelection.add(id);
    for (const option of options)
      option.setAttribute('aria-selected', String(checkbox.checked && selected.has(option.dataset.dropdownValue)));
    caption.textContent = active.length === 1 ? active[0][1] :
      active.length ? active.length + ' obligaciones seleccionadas' : placeholder;
    caption.dataset.tooltip = active.length ? active.map(([, title]) => title).join(', ') : placeholder;
    if (checkbox.checked && (!active.length || conflict)) trigger.setAttribute('aria-invalid', 'true');
    else trigger.removeAttribute('aria-invalid');
    error.textContent = conflict ? 'Elige solo una obligación de cada grupo o desactiva el calendario.' : '';
  }

  checkbox.addEventListener('change', updateSelection);
  trigger.addEventListener('input', () => {
    selected.clear();
    selected.add(row.querySelector('input[type="hidden"]').value);
    updateSelection();
  });
  updateSelection();
  return row;
}

function renderObligations() {
  const options = $('options');
  options.replaceChildren();
  for (const type of calendarTypes.filter(type => type !== 'ICA')) {
    const choices = distinctObligations(nationalDeadlines.filter(row => row.calendar === type));
    if (!choices.length) continue;
    const fieldset = document.createElement('fieldset');
    const legend = document.createElement('legend');
    legend.textContent = type;
    fieldset.id = 'national-' + type;
    fieldset.append(legend);
    if (type === 'Retefuente') {
      fieldset.append(...choices.map(([id, caption]) => obligationChoice(id, caption, nationalSelection.has(id))));
      fieldset.onchange = ({ target }) => {
        if (target.checked) nationalSelection.add(target.value);
        else nationalSelection.delete(target.value);
      };
    } else {
      fieldset.append(renderNationalDropdown(type, choices, legend));
    }
    options.append(fieldset);
  }
}

function edit(existing) {
  showAdminSection('company-section');
  editing = existing && Boolean(profile());
  const c = editing ? profile() : { name: '', end: '', ids: [], municipalities: [], lead: 3 };
  $('formTitle').textContent = editing ? 'Empresa y alertas' : 'Agregar empresa';
  $('alias').value = c.name;
  $('nit').value = c.end;
  $('alert-settings').innerHTML = configurationControls.render({
    key: 'lead', kind: 'dropdown', label: 'Alertas', required: true,
    options: alertChoices, value: String(c.lead)
  }, 'tax-alert');
  $('alert-settings').querySelector('[data-config-picker]').setAttribute('aria-describedby', 'help');
  $('error').textContent = '';
  $('remove').hidden = !editing;
  nationalSelection = new Set(c.ids.filter(id => obligationScope(id) === ''));
  renderObligations();
  $('save-company').disabled = municipalityLoadFailed;
  renderMunicipalities(c);
  describeAlert();
  if (!dialog.open) dialog.showModal();
  renderAdminCompanies();
  requestAnimationFrame(() => positionTabMarker(adminTablist));
}
$('editor').onsubmit = async (ev) => {
  ev.preventDefault();
  if (municipalityLoadFailed || savingState) return;
  const end = suffix($('nit').value),
    name = $('alias').value.trim();
  const ids = [...nationalSelection];
  const locations = [...municipalSelection.keys()];
  ids.push(...[...municipalSelection.values()].flatMap(ids => [...ids]));
  if (!end || !name) {
    notice($('error'), 'error', 'Revisa los datos de la empresa', 'Escribe un nombre y un NIT válido.');
    $('error').scrollIntoView({ block: 'nearest' });
    return;
  }
  const incompleteGroup = $('options').querySelector('[aria-invalid="true"]');
  if (incompleteGroup) {
    const groupError = incompleteGroup.closest('.national-dropdown').querySelector('.widget-config-error');
    if (!groupError.textContent) groupError.textContent = 'Elige una obligación para este calendario.';
    incompleteGroup.focus();
    return;
  }
  for (const [code, selected] of municipalSelection) {
    const groups = obligationChoiceGroups(coverageFor(code).choices);
    if (!groups.length && !addedMunicipalities.has(code)) continue;
    const issue = municipalSelectionIssue(groups, selected);
    if (!issue) continue;
    const municipality = municipalityData.get(code)?.name ?? code;
    notice($('error'), 'error', 'Revisa el calendario de ' + municipality, issue);
    const row = $('selected-municipality-' + code);
    (row.querySelector('input:checked') ?? row.querySelector('input, button')).focus();
    return;
  }
  if (
    state.profiles.some(
      (p, i) => !(editing && i === state.index) && fold(p.name) === fold(name) && p.end === end,
    )
  ) {
    notice($('error'), 'error', 'La empresa ya existe', 'Ya hay una empresa con este alias y terminación.');
    $('error').scrollIntoView({ block: 'nearest' });
    return;
  }
  const c = {
    companyId: editing ? profile().companyId : crypto.randomUUID(),
    name,
    end,
    ids,
    municipalities: locations,
    done: editing && profile().end === end ? profile().done : [],
    lead: Number(ev.currentTarget.elements.lead.value),
  };
  const index = editing ? state.index : state.profiles.length;
  const profiles = [...state.profiles];
  profiles[index] = c;
  const nextState = { ...state, index, profiles };
  $('save-company').disabled = true;
  const saved = await commitState(nextState);
  $('save-company').disabled = municipalityLoadFailed;
  if (!saved) return;
  $('nit').value = '';
  if (admin) {
    edit(Boolean(profile()));
    $('csv-status').textContent = '';
    showAdminToast('', 'Se guardaron los datos de ' + c.name + '.', $('save-company'));
  } else dialog.close();
  reset();
};
let pendingRemoval;
$('remove').onclick = () => {
  if (!editing || !profile() || companyRemoval.open) return;
  pendingRemoval = profile();
  $('company-removal-name').textContent = '«' + pendingRemoval.name + '»';
  companyRemoval.showModal();
};
function closeCompanyRemoval() {
  pendingRemoval = undefined;
  companyRemoval.close();
}
$('cancel-company-removal').onclick = $('close-company-removal').onclick = closeCompanyRemoval;
companyRemoval.oncancel = event => {
  event.preventDefault();
  closeCompanyRemoval();
};
$('confirm-company-removal').onclick = async () => {
  if (!companyRemoval.open) return;
  const company = pendingRemoval;
  const index = state.profiles.indexOf(company);
  closeCompanyRemoval();
  if (index < 0) return;
  const profiles = state.profiles.filter(item => item !== company);
  if (!await commitState({ ...state, profiles, index: 0 })) return;
  if (admin) {
    edit(Boolean(profile()));
    $('csv-status').textContent = '';
    notice($('error'), 'success', 'Empresa retirada', company.name);
    $('error').scrollIntoView({ block: 'nearest' });
    $('alias').focus({ preventScroll: true });
  } else dialog.close();
  reset();
};
function startEdit(existing) {
  if (!host || admin) { edit(existing); return; }
  localStorage.setItem('deskbars.tax.admin-mode', existing ? 'edit' : 'new');
  host.postMessage({ action: 'admin' });
}
$('add').onclick = () => startEdit(false);
$('alerts').onclick = $('settings').onclick = () => startEdit(true);
$('company-picker').addEventListener('input', async () => {
  const value = $('company-picker').querySelector('input[type="hidden"]').value;
  if (value === '') return;
  if (!await commitState({ ...state, index: Number(value) }, { selectionOnly: true })) calendarCompanySignature = undefined;
  reset();
});
$('search').oninput = render;
$('deadline-search-clear').onclick = () => {
  $('search').value = '';
  render();
  $('search').focus({ preventScroll: true });
};
$('upcoming').onclick = reset;
$('history').onclick = () => {
  $('search').value = '';
  browse = false;
  day = '';
  historyMode = true;
  render();
};
$('today').onclick = reset;
for (const [id, delta] of [
  ['prev', -1],
  ['next', 1],
])
  $(id).onclick = () => {
    const d = new Date(month + '-01T00:00Z');
    d.setUTCMonth(d.getUTCMonth() + delta);
    month = monthOf(iso(d));
    day = '';
    browse = true;
    historyMode = false;
    $('search').value = '';
    render();
  };
function refreshSystemControls(firstLoad) {
  if (!dialog.open) return;
  $('save-company').disabled = municipalityLoadFailed;
  if (firstLoad && !municipalityLoadFailed) {
    const company = editing ? profile() : { ids: [], municipalities: [] };
    nationalSelection = new Set(company.ids.filter(id => obligationScope(id) === ''));
    renderObligations();
    renderMunicipalities(company);
    return;
  }
  renderObligations();
  renderSelectedMunicipalities();
  renderMunicipalResults();
}
$('close').hidden = !host;
$('close').onclick = () => {
  if (!savingState) host.postMessage({ action: 'close' });
};
render();
if (host) {
  if (admin) renderCsvInventory();
  host.postMessage({ action: 'ready' });
  requestAnimationFrame(() => requestAnimationFrame(() => {
    host.postMessage({ action: 'tax-surface-rendered' });
  }));
} else loadStandaloneSystem();
if (admin) {
  const mode = localStorage.getItem('deskbars.tax.admin-mode');
  localStorage.removeItem('deskbars.tax.admin-mode');
  edit(mode !== 'new');
}
if (!host && !admin && location.hash === '#alertas') edit(true);
let rendered = today();
setInterval(() => {
  if (rendered !== today()) {
    rendered = today();
    reset();
  }
}, 60000);
