"use strict";

const configurationControls = (() => {
  const dialog = document.querySelector("#configure-widget, #tax-settings");
  const escape = value => String(value ?? "").replace(/[&<>"']/g, char =>
    ({ "&": "&amp;", "<": "&lt;", ">": "&gt;", '"': "&quot;", "'": "&#39;" })[char]);
  const monthFormat = new Intl.DateTimeFormat("es-CO", { month: "long", year: "numeric", timeZone: "UTC" });
  const dateFormat = new Intl.DateTimeFormat("es-CO", { dateStyle: "medium", timeZone: "UTC" });
  const dayLabel = new Intl.DateTimeFormat("es-CO", { dateStyle: "full", timeZone: "UTC" });
  let active;

  /** Selects the renderer for each declared settings field and attaches its validation message. */
  function render(field, index) {
    const id = "widget-config-field-" + escape(index);
    const key = escape(field.key);
    const common = ' id="' + id + '" data-config-key="' + key + '" aria-describedby="' + id + '-error"';
    const name = ' name="' + key + '"';
    const value = ' value="' + escape(field.value) + '"';
    const limits = (field.minimum == null ? "" : ' min="' + escape(field.minimum) + '"') +
      (field.maximum == null ? "" : ' max="' + escape(field.maximum) + '"');
    const error = '<small id="' + id + '-error" class="widget-config-error" data-config-error="' + key + '" role="alert"></small>';
    const kind = field.options?.length && !["dropdown", "datetime", "time", "number", "url"].includes(field.kind)
      ? "range" : field.kind;
    const renderControl = fieldRenderers.get(kind) ?? fieldRenderers.get("text");
    const control = renderControl(field, { id, common, name, value, limits });
    if (kind === "range") return control + error + "</div>";
    if (kind === "boolean") return "<div>" + control + error + "</div>";
    const label = '<label class="field-label" id="' + id + '-label" for="' + id + '">' + escape(field.label) +
      (field.required ? "" : ' <span class="quiet">(opcional)</span>') + "</label>";
    return "<div>" + label + control + error + "</div>";
  }

  const fieldRenderers = new Map([
    ["dropdown", (field, { id, common, name, value }) => dropdown(field, id, common, name, value)],
    ["datetime", (field, { id, common, name, value }) => calendar(field, id, common, name, value)],
    ["time", (field, { id, common, name, value }) => timePicker(field, id, common, name, value)],
    ["number", (field, { common, name, value, limits }) =>
      number(common + name + value + limits + ' step="' + escape(field.step ?? 1) + '"', field.label)],
    ["range", range],
    ["boolean", (field, { common, name }) => toggle(field.label,
      '<input type="checkbox" role="switch"' + common + name + (field.value === "true" ? " checked" : "") + ">")],
    ["text", textInput],
    ["url", textInput]
  ]);

  /** Renders a text or URL field with the length limit supplied by the host. */
  function textInput(field, { common, name, value }) {
    const type = field.kind === "url" ? "url" : "text";
    return '<input class="field widget-text-field" type="' + type + '"' + common + name + value +
      ' maxlength="' + escape(field.maxLength ?? 160) + '" spellcheck="false" placeholder="' + escape(field.placeholder) +
      '"' + (field.required ? " required" : "") + ">";
  }

  /** Renders a numeric slider or a slider backed by declared options. */
  function range(field, { id, common, name, limits }) {
    const options = field.options?.length ? field.options : null;
    const position = options ? Math.max(0, options.findIndex(option => option.value === field.value)) : field.value;
    const caption = options ? options[position].label : rangeCaption(position, field.unit ?? "");
    const attributes = options
      ? ' min="0" max="' + (options.length - 1) + '" step="1" data-config-options="' + escape(JSON.stringify(options)) + '"'
      : name + limits + ' step="' + escape(field.step ?? 1) + '" data-config-unit="' + escape(field.unit) + '"';
    const hidden = options ? '<input type="hidden"' + name + ' value="' + escape(options[position].value) + '">' : "";
    return '<div class="widget-config-range"><div class="widget-config-range-heading">' +
      '<label for="' + id + '">' + escape(field.label) + '</label><output for="' + id + '">' + escape(caption) +
      '</output></div><input type="range"' + common + attributes + ' value="' + escape(position) +
      '" aria-valuetext="' + escape(caption) + '">' + hidden;
  }

  /** Formats the label shown next to a slider's current value. */
  function rangeCaption(value, unit) {
    if (unit === "seconds") return value + (Number(value) === 1 ? " segundo" : " segundos");
    return unit ? value + " " + unit : value;
  }

  /** Renders a numeric field with increment and decrement controls. */
  function number(attributes, label) {
    const arrow = (direction, title, path) => '<button type="button" tabindex="-1" data-number-step="' + direction +
      '" aria-label="' + escape(title + " " + label) + '">' +
      '<svg aria-hidden="true" viewBox="0 0 12 8" fill="none" stroke="currentColor" stroke-width="1.25" ' +
      'stroke-linecap="round" stroke-linejoin="round"><path d="' + path + '"/></svg></button>';
    return '<div class="config-number"><input class="field widget-text-field" type="number"' + attributes +
      '><div class="config-number-arrows">' + arrow("up", "Aumentar", "M2 5.5 6 2.5 10 5.5") +
      arrow("down", "Disminuir", "M2 2.5 6 5.5 10 2.5") + "</div></div>";
  }

  /** Builds the shared trigger and hidden panel for a dropdown or calendar. */
  function picker(id, common, value, trigger, panel, role, extra = "", detail) {
    const caption = detail ? dropdownDetail(detail, trigger) : trigger;
    return '<div class="config-picker"><button type="button" class="field position-trigger" data-config-picker="' +
      role + '" aria-expanded="false" aria-haspopup="' + (role === "dropdown" ? "listbox" : "dialog") +
      '" aria-controls="' + id + '-panel" aria-labelledby="' + id + '-label ' + id + '-value"' + common + '>' +
      '<span class="config-picker-value" id="' + id + '-value" data-tooltip="' + trigger + '">' + caption + "</span>" + extra + "</button>" +
      value + '<div id="' + id + '-panel" class="position-menu config-picker-panel' +
      (role === "time" ? ' time-picker-panel" popover="manual"' : '"') + ' hidden' +
      (role === "calendar" ? ' role="dialog" aria-modal="true" aria-label="Seleccionar fecha y hora"' :
        ' role="' + (role === "lookup" || role === "time" ? "dialog" : "listbox") + '" aria-labelledby="' + id + '-label"') +
      ">" + panel + "</div></div>";
  }

  /** Renders the selectable values for a dropdown field. */
  function dropdown(field, id, common, name, value) {
    const placeholder = field.placeholder || "Selecciona una opción";
    const text = field.selectedLabel || field.options.find(option => option.value === field.value)?.label || field.value || placeholder;
    if (field.lookup) {
      return picker(id, common + ' data-choice-lookup data-choice-parent="' + escape(field.lookup.dependsOn) +
        '" data-choice-placeholder="' + escape(placeholder) + '"',
        '<input type="hidden"' + name + value + '>', escape(text),
        '<input type="search" class="field widget-text-field" data-choice-search placeholder="Buscar…" aria-label="Buscar: ' +
        escape(field.label.toLowerCase()) + ' options" autocomplete="off">' +
        '<div data-choice-list role="listbox" aria-labelledby="' + id + '-label"></div><p class="choice-message quiet" data-choice-message role="status"></p>',
        "lookup", '<span class="position-chevron" aria-hidden="true"></span>');
    }
    const options = field.required ? field.options : [{ value: "", label: "Ninguno" }, ...field.options];
    return picker(id, common, '<input type="hidden"' + name + value + '>', escape(text),
      dropdownRows(options, field.value, field.detail), "dropdown", '<span class="position-chevron" aria-hidden="true"></span>', field.detail);
  }

  function dropdownDetail(detail, escapedLabel) {
    return '<span class="dropdown-detail"><span class="dropdown-detail-title">' + escape(detail.title) +
      '</span><small>' + escape(detail.subtitle) + '</small><span data-dropdown-label>' + escapedLabel + '</span></span>';
  }

  /** Renders a list of static or dynamically loaded choices. */
  function dropdownRows(options, selected, detail) {
    return options.map(option => '<button type="button" class="position-option" role="option" tabindex="-1"' +
      ' data-dropdown-value="' + escape(option.value) + '" aria-selected="' + (option.value === selected) + '">' +
      (detail ? dropdownDetail(detail, escape(option.label)) : escape(option.label)) + "</button>").join("");
  }

  function timePicker(field, id, common, name, value) {
    function part(key, label, count) {
      const partId = id + "-" + key;
      const options = Array.from({ length: count }, (_, index) => {
        const digits = String(index).padStart(2, "0");
        return { value: digits, label: digits };
      });
      return '<div class="time-picker-part"><span id="' + partId + '-label">' + label + '</span>' +
        '<button class="field position-trigger" type="button" data-time-part="' + key +
        '" aria-haspopup="listbox" aria-expanded="false" aria-controls="' + partId + '-list" aria-labelledby="' +
        partId + '-label ' + partId + '-value"><span id="' + partId + '-value" data-time-value>—</span>' +
        '<span class="position-chevron" aria-hidden="true"></span></button>' +
        '<div class="time-picker-options" id="' + partId + '-list" role="listbox" aria-labelledby="' +
        partId + '-label" hidden>' + dropdownRows(options, "") + '</div></div>';
    }
    const panel = '<fieldset class="time-picker-fields"><legend>Hora <small>(24 h)</small></legend><div>' +
      part("hour", "Hora", 24) + part("minute", "Minuto", 60) + '</div></fieldset>' +
      '<div class="calendar-footer time-picker-footer">' +
      (field.required ? '' : '<button type="button" class="button ghost" data-time-clear>Borrar</button>') +
      '<button type="button" class="button ghost" data-time-cancel>Cancelar</button>' +
      '<button type="button" class="button primary" data-time-apply disabled>Aplicar</button></div>';
    const icon = '<svg class="calendar-icon" aria-hidden="true" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="1.65" stroke-linecap="round">' +
      '<circle cx="12" cy="12" r="8.5"/><path d="M12 7.6v4.8l3 1.8"/></svg>' +
      '<span class="position-chevron" aria-hidden="true"></span>';
    return picker(id, common, '<input type="hidden"' + name + value + '>', escape(field.value || "Selecciona la hora"),
      panel, "time", icon);
  }

  // The hour and minute remain a draft until both are selected and Apply is pressed.
  function renderTimeDraft() {
    const { panel, time } = active;
    for (const part of panel.querySelectorAll("[data-time-part]")) {
      const choice = time[part.dataset.timePart];
      part.querySelector("[data-time-value]").textContent = choice || "—";
      const list = part.nextElementSibling;
      for (const option of list.querySelectorAll("[data-dropdown-value]"))
        option.setAttribute("aria-selected", String(option.dataset.dropdownValue === choice));
    }
    panel.querySelector("[data-time-apply]").disabled = !time.hour || !time.minute;
  }

  function closeTimeOptions(returnFocus = false) {
    const part = active.timePart;
    if (!part) return;
    active.timePart = undefined;
    part.setAttribute("aria-expanded", "false");
    part.nextElementSibling.hidden = true;
    positionPopup();
    if (returnFocus) part.focus({ preventScroll: true });
  }

  function openTimeOptions(part, last = false) {
    if (active.timePart === part) {
      closeTimeOptions(true);
      return;
    }
    closeTimeOptions();
    active.timePart = part;
    part.setAttribute("aria-expanded", "true");
    const list = part.nextElementSibling;
    list.hidden = false;
    positionPopup();
    (list.querySelector('[aria-selected="true"]') ?? (last ? list.lastElementChild : list.firstElementChild)).focus();
  }

  /** Renders the calendar and time controls for a date-time field. */
  function calendar(field, id, common, name, value) {
    const panel = '<div class="calendar-header"><button class="icon-button" type="button" data-calendar-month="-1" aria-label="Mes anterior">' +
      '<span class="control-chevron" aria-hidden="true"></span></button><strong data-calendar-caption aria-live="polite"></strong>' +
      '<button class="icon-button" type="button" data-calendar-month="1" aria-label="Mes siguiente">' +
      '<span class="control-chevron" aria-hidden="true"></span></button></div><div class="calendar-weekdays" aria-hidden="true">' +
      ["Dom", "Lun", "Mar", "Mié", "Jue", "Vie", "Sáb"].map(day => "<span>" + day + "</span>").join("") +
      '</div><div class="calendar-days" role="group" aria-label="Días"></div>' +
      '<div class="calendar-time"><span>Hora <small>(24 h)</small></span>' +
      number(' data-calendar-hour min="0" max="23" step="1" required aria-label="Horas"', "hours") +
      '<span aria-hidden="true">:</span>' +
      number(' data-calendar-minute min="0" max="59" step="1" required aria-label="Minutos"', "minutes") + "</div>" +
      '<div class="calendar-footer"><button type="button" class="button ghost" data-calendar-today>Hoy</button>' +
      (field.required ? "" : '<button type="button" class="button ghost" data-calendar-clear>Borrar</button>') +
      '<button type="button" class="button ghost" data-calendar-cancel>Cancelar</button>' +
      '<button type="button" class="button primary" data-calendar-apply>Aplicar</button></div>';
    const icon = '<svg class="calendar-icon" aria-hidden="true" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="1.65" stroke-linecap="round">' +
      '<rect x="3.5" y="5.5" width="17" height="15" rx="2"/><path d="M7.5 3.5v4m9-4v4m-13 3h17"/></svg>';
    return picker(id, common, '<input type="hidden"' + name + value + '>', escape(calendarText(field.value)),
      panel, "calendar", icon);
  }

  /** Formats the selected date and time for the calendar trigger. */
  function calendarText(value) {
    if (!value) return "Selecciona la fecha y la hora";
    const [date, time] = value.split("T");
    return dateFormat.format(parseDay(date)) + " · " + time;
  }

  /** Constructs a calendar day using UTC to avoid local daylight-saving offsets. */
  function dayAt(year, month, day) {
    const date = new Date(0);
    date.setUTCFullYear(year, month, day);
    return date;
  }

  /** Parses a canonical year-month-day value. */
  function parseDay(value) {
    const [year, month, day] = value.split("-").map(Number);
    return dayAt(year, month - 1, day);
  }

  /** Serializes a calendar day for the editor's date-time value. */
  function isoDay(date) {
    return date.toISOString().slice(0, 10);
  }

  /** Returns the local calendar date represented without a time-zone offset. */
  function today() {
    const now = new Date();
    return dayAt(now.getFullYear(), now.getMonth(), now.getDate());
  }

  /** Renders the month grid and restores focus to the selected day. */
  function showMonth(date, focus) {
    const panel = active.panel;
    const month = dayAt(date.getUTCFullYear(), date.getUTCMonth(), 1);
    panel.dataset.month = isoDay(month);
    panel.querySelector("[data-calendar-caption]").textContent = monthFormat.format(month);
    const start = dayAt(month.getUTCFullYear(), month.getUTCMonth(), 1 - month.getUTCDay());
    const current = isoDay(today());
    const focused = isoDay(date);
    panel.querySelector(".calendar-days").innerHTML = Array.from({ length: 42 }, (_, index) => {
      const day = dayAt(start.getUTCFullYear(), start.getUTCMonth(), start.getUTCDate() + index);
      if (day.getUTCFullYear() < 1 || day.getUTCFullYear() > 9999) return "<span></span>";
      const iso = isoDay(day);
      return '<button type="button" data-calendar-day="' + iso + '" tabindex="' + (iso === focused ? "0" : "-1") +
        '" aria-pressed="' + (iso === panel.dataset.selectedDay) + '" aria-label="' + escape(dayLabel.format(day)) +
        '"' + (iso === current ? ' aria-current="date"' : "") +
        (day.getUTCMonth() === month.getUTCMonth() ? "" : ' class="calendar-outside"') + ">" + day.getUTCDate() + "</button>";
    }).join("");
    panel.querySelector('[data-calendar-month="-1"]').disabled = month.getUTCFullYear() === 1 && month.getUTCMonth() === 0;
    panel.querySelector('[data-calendar-month="1"]').disabled = month.getUTCFullYear() === 9999 && month.getUTCMonth() === 11;
    if (focus) panel.querySelector('[tabindex="0"]')?.focus({ preventScroll: true });
  }

  /** Places the active picker relative to its trigger and inside the viewport. */
  function positionPopup() {
    if (!active) return;
    const { trigger, panel } = active;
    const bounds = trigger.getBoundingClientRect();
    const gap = 6;
    const margin = 8;
    const time = active.trigger.dataset.configPicker === "time";
    const width = Math.min(bounds.width, innerWidth - 2 * margin, time ? 284 : Infinity);
    panel.style.width = width + "px";
    panel.style.left = Math.max(margin, Math.min(bounds.left, innerWidth - width - margin)) + "px";
    panel.style.maxHeight = "";
    const below = innerHeight - bounds.bottom - gap - margin;
    const above = bounds.top - gap - margin;
    const preferAbove = panel.offsetHeight > below && above > below;
    const room = preferAbove ? above : below;
    if (panel.offsetHeight > room) {
      const maxHeight = time ? innerHeight - 2 * margin : Math.max(panel.hasAttribute("popover") ? 0 : 120, room);
      panel.style.maxHeight = maxHeight + "px";
    }
    const y = preferAbove ? bounds.top - gap - panel.offsetHeight : bounds.bottom + gap;
    panel.style.top = Math.max(margin, Math.min(y, innerHeight - panel.offsetHeight - margin)) + "px";
  }

  /** Dismisses the active picker and optionally restores trigger focus. */
  function closePopup(returnFocus = false) {
    if (!active) return;
    closeTimeOptions();
    const { trigger, panel } = active;
    active = undefined;
    trigger.setAttribute("aria-expanded", "false");
    if (panel.hasAttribute("popover")) panel.hidePopover();
    panel.hidden = true;
    if (returnFocus) trigger.focus({ preventScroll: true });
  }

  /** Opens a picker and initializes its selection and keyboard focus. */
  function openPopup(trigger) {
    if (active?.trigger === trigger) {
      if (trigger.dataset.configPicker !== "calendar") closePopup(true);
      return;
    }
    closePopup();
    const container = trigger.closest(".config-picker");
    const panel = container.querySelector(".config-picker-panel");
    const field = container.querySelector('input[type="hidden"]');
    active = { trigger, panel, field };
    trigger.setAttribute("aria-expanded", "true");
    panel.hidden = false;
    if (panel.hasAttribute("popover")) panel.showPopover();
    if (trigger.dataset.configPicker === "calendar") {
      const [date, time] = field.value.split("T");
      const initial = date ? parseDay(date) : today();
      panel.dataset.selectedDay = isoDay(initial);
      const [hours, minutes] = time?.split(":") ?? ["09", "00"];
      panel.querySelector("[data-calendar-hour]").value = hours;
      panel.querySelector("[data-calendar-minute]").value = minutes;
      showMonth(initial, false);
    } else if (trigger.dataset.configPicker === "time") {
      const [hour, minute] = field.value.split(":");
      active.time = { hour, minute };
      renderTimeDraft();
    }
    trigger.dispatchEvent(new Event("widgetpickeropen"));
    positionPopup();
    if (trigger.hasAttribute("data-choice-lookup")) {
      panel.querySelector("[data-choice-search]").focus({ preventScroll: true });
      requestChoices(trigger);
      return;
    }
    (panel.querySelector('[aria-selected="true"]:not(:disabled), [tabindex="0"]') ?? panel.querySelector("button:not(:disabled)"))?.focus();
  }

  /** Loads choices for what the form currently has selected in the parent field. */
  function requestChoices(trigger) {
    const panel = trigger.closest(".config-picker").querySelector(".config-picker-panel");
    const parentKey = trigger.dataset.choiceParent;
    const dependency = choiceDependency(trigger);
    if (trigger.dataset.choicesLoaded === dependency) return;
    panel.querySelector("[data-choice-list]").replaceChildren();
    panel.querySelector("[data-choice-message]").textContent =
      parentKey && !dependency ? "Elige primero la opción anterior." : "Cargando opciones…";
    if (parentKey && !dependency) return;
    trigger.dispatchEvent(new CustomEvent("loadwidgetchoices", { bubbles: true, detail: { dependency } }));
  }

  /** Reads the dependency inside this picker's own form. */
  function choiceDependency(trigger) {
    const key = trigger.dataset.choiceParent;
    return key ? trigger.closest("form").elements.namedItem(key)?.value ?? "" : "";
  }

  /** Updates long captions while keeping the full text accessible on hover. */
  function setCaption(trigger, label) {
    const caption = trigger.querySelector(".config-picker-value");
    const value = caption.querySelector("[data-dropdown-label]") ?? caption;
    value.textContent = label;
    caption.dataset.tooltip = label;
  }

  /** Applies the host's result without changing the saved selection. */
  function setChoices(trigger, dependency, options, error) {
    const container = trigger.closest(".config-picker");
    const panel = container.querySelector(".config-picker-panel");
    const value = container.querySelector('input[type="hidden"]').value;
    const selected = options.find(option => option.value === value);
    if (selected) setCaption(trigger, selected.label);
    panel.querySelector("[data-choice-list]").innerHTML = dropdownRows(options, value);
    panel.querySelector("[data-choice-message]").textContent = error ?? (options.length ? "" : "No hay opciones disponibles.");
    if (!error) trigger.dataset.choicesLoaded = dependency;
    if (options.length) filterChoices(panel);
    if (active?.trigger === trigger) positionPopup();
  }

  /** Filters the searchable dropdown using accent-insensitive text. */
  function filterChoices(panel) {
    const normalize = text => text.normalize("NFD").replace(/\p{Diacritic}/gu, "").toLowerCase();
    const terms = normalize(panel.querySelector("[data-choice-search]").value.trim()).split(/\s+/);
    const options = [...panel.querySelectorAll("[data-dropdown-value]")];
    for (const option of options) {
      const label = normalize(option.textContent);
      option.hidden = !terms.every(term => label.includes(term));
    }
    if (options.length)
      panel.querySelector("[data-choice-message]").textContent = options.some(option => !option.hidden) ? "" : "No se encontraron resultados.";
  }

  /** Stores the selected picker value and notifies the configuration form. */
  function setValue(value, label) {
    const { field, trigger, panel } = active;
    const changed = field.value !== value;
    field.value = value;
    setCaption(trigger, label);
    for (const option of panel.querySelectorAll("[data-dropdown-value]"))
      option.setAttribute("aria-selected", String(option.dataset.dropdownValue === value));
    const dependents = changed
      ? trigger.closest("form")?.querySelectorAll('[data-choice-parent="' + CSS.escape(trigger.dataset.configKey) + '"]') ?? []
      : [];
    for (const dependent of dependents) {
      const container = dependent.closest(".config-picker");
      container.querySelector('input[type="hidden"]').value = "";
      setCaption(dependent, dependent.dataset.choicePlaceholder || "Selecciona una opción");
      container.querySelector("[data-choice-search]").value = "";
      delete dependent.dataset.choicesLoaded;
    }
    closePopup(true);
    trigger.dispatchEvent(new Event("input", { bubbles: true }));
  }

  /** Shifts the calendar day by months while keeping it within the destination month. */
  function moveMonth(day, offset) {
    const month = dayAt(day.getUTCFullYear(), day.getUTCMonth() + offset, 1);
    if (month.getUTCFullYear() < 1 || month.getUTCFullYear() > 9999) return day;
    const lastDay = dayAt(month.getUTCFullYear(), month.getUTCMonth() + 1, 0).getUTCDate();
    return dayAt(month.getUTCFullYear(), month.getUTCMonth(), Math.min(day.getUTCDate(), lastDay));
  }

  document.addEventListener("click", event => {
    const button = event.target.closest("button");
    if (!button) return;
    if (button.dataset.numberStep) {
      const field = button.closest(".config-number").querySelector("input");
      if (button.dataset.numberStep === "up") field.stepUp();
      else field.stepDown();
      field.focus({ preventScroll: true });
      field.dispatchEvent(new Event("input", { bubbles: true }));
      return;
    }
    if (button.hasAttribute("data-config-picker")) {
      openPopup(button);
      return;
    }
    if (!active?.panel.contains(button)) return;
    const panel = active.panel;
    if (active.time) {
      if (button.hasAttribute("data-time-part")) openTimeOptions(button);
      else if (active.timePart?.nextElementSibling.contains(button)) {
        active.time[active.timePart.dataset.timePart] = button.dataset.dropdownValue;
        renderTimeDraft();
        closeTimeOptions(true);
      } else if (button.hasAttribute("data-time-clear")) setValue("", "Selecciona la hora");
      else if (button.hasAttribute("data-time-cancel")) closePopup(true);
      else if (button.hasAttribute("data-time-apply")) {
        const value = active.time.hour + ":" + active.time.minute;
        setValue(value, value);
      }
      return;
    }
    if (button.hasAttribute("data-dropdown-value")) {
      const value = button.dataset.dropdownValue;
      if (panel.hasAttribute("data-confirm-choices")) {
        active.trigger.dispatchEvent(new CustomEvent("widgetchoice", { detail: value }));
        return;
      }
      const label = button.querySelector("[data-dropdown-label]")?.textContent ?? button.textContent;
      setValue(value, value ? label : "Selecciona una opción");
    } else if (button.dataset.calendarMonth) {
      showMonth(moveMonth(parseDay(panel.dataset.month), Number(button.dataset.calendarMonth)), false);
    } else if (button.dataset.calendarDay) {
      panel.dataset.selectedDay = button.dataset.calendarDay;
      showMonth(parseDay(button.dataset.calendarDay), true);
    } else if (button.hasAttribute("data-calendar-today")) {
      panel.dataset.selectedDay = isoDay(today());
      showMonth(today(), true);
    } else if (button.hasAttribute("data-calendar-clear")) {
      setValue("", "Selecciona la fecha y la hora");
    } else if (button.hasAttribute("data-calendar-cancel")) {
      closePopup(true);
    } else if (button.hasAttribute("data-calendar-apply")) {
      const hour = panel.querySelector("[data-calendar-hour]");
      const minute = panel.querySelector("[data-calendar-minute]");
      if (!hour.reportValidity() || !minute.reportValidity()) return;
      const value = panel.dataset.selectedDay + "T" + String(hour.valueAsNumber).padStart(2, "0") + ":" +
        String(minute.valueAsNumber).padStart(2, "0");
      setValue(value, calendarText(value));
    }
  });

  document.addEventListener("keydown", event => {
    const key = event.key;
    if (key === "Escape" && active) {
      event.preventDefault();
      event.stopPropagation();
      if (active.timePart) closeTimeOptions(true);
      else closePopup(true);
      return;
    }
    if (key === "Tab" && calendarOpen()) {
      const controls = [...active.panel.querySelectorAll('button:not(:disabled):not([tabindex="-1"]), input:not(:disabled)')];
      const first = controls[0];
      const last = controls.at(-1);
      if (event.shiftKey ? event.target === first : event.target === last) {
        event.preventDefault();
        (event.shiftKey ? last : first).focus();
      }
      return;
    }
    const target = event.target;
    if (target.matches("[data-config-picker]:not(:disabled)") && (key === "ArrowDown" || key === "ArrowUp")) {
      event.preventDefault();
      if (active?.trigger !== target) openPopup(target);
      return;
    }
    if (!active?.panel.contains(target)) return;
    if (target.hasAttribute("data-time-part") && (key === "ArrowDown" || key === "ArrowUp")) {
      event.preventDefault();
      openTimeOptions(target, key === "ArrowUp");
      return;
    }
    if (key === "Enter" && target.matches("[data-calendar-hour], [data-calendar-minute]")) {
      event.preventDefault();
      active.panel.querySelector("[data-calendar-apply]").click();
      return;
    }
    if (target.matches("[data-choice-search]") && ["ArrowDown", "Enter"].includes(key)) {
      event.preventDefault();
      const first = active.panel.querySelector("[data-dropdown-value]:not([hidden])");
      if (key === "Enter") first?.click();
      else first?.focus();
      return;
    }
    if (target.matches("[data-dropdown-value]") && ["ArrowUp", "ArrowDown", "Home", "End"].includes(key)) {
      event.preventDefault();
      const options = [...target.parentElement.children].filter(option => !option.hidden && !option.disabled);
      const index = options.indexOf(target);
      const next = key === "Home" ? 0 : key === "End" ? options.length - 1 :
        Math.max(0, Math.min(options.length - 1, index + (key === "ArrowDown" ? 1 : -1)));
      options[next].focus();
    }
    if (target.dataset.calendarDay) {
      const day = parseDay(target.dataset.calendarDay);
      const offsets = { ArrowLeft: -1, ArrowRight: 1, ArrowUp: -7, ArrowDown: 7,
        Home: -day.getUTCDay(), End: 6 - day.getUTCDay() };
      const next = key === "PageUp" || key === "PageDown"
        ? moveMonth(day, (key === "PageUp" ? -1 : 1) * (event.shiftKey ? 12 : 1))
        : Object.hasOwn(offsets, key) ? dayAt(day.getUTCFullYear(), day.getUTCMonth(), day.getUTCDate() + offsets[key]) : null;
      if (!next) return;
      event.preventDefault();
      if (next.getUTCFullYear() >= 1 && next.getUTCFullYear() <= 9999) showMonth(next, true);
    }
  });

  /** Indicates whether the active picker is a calendar. */
  function calendarOpen() {
    return active?.trigger.dataset.configPicker === "calendar";
  }

  /** Checks whether the interaction occurred outside the active picker. */
  function outsidePopup(target) {
    return active && !active.panel.contains(target) && !active.trigger.contains(target);
  }

  document.addEventListener("pointerdown", event => {
    if (!outsidePopup(event.target)) return;
    if (calendarOpen()) event.preventDefault();
    else closePopup();
  });
  dialog.addEventListener("click", event => {
    if (!calendarOpen() || !outsidePopup(event.target)) return;
    event.preventDefault();
    event.stopPropagation();
  }, true);
  document.addEventListener("focusin", event => {
    const part = active?.timePart;
    if (part && !part.parentElement.contains(event.target)) closeTimeOptions();
    if (!active || active.panel.contains(event.target)) return;
    if (calendarOpen() && dialog.contains(event.target))
      (active.panel.querySelector('[tabindex="0"]') ?? active.panel.querySelector("button")).focus({ preventScroll: true });
    else if (event.target !== active.trigger)
      closePopup();
  });
  dialog.addEventListener("close", () => closePopup());
  document.addEventListener("scroll", event => {
    if (!active?.time || !active.panel.contains(event.target)) positionPopup();
  }, true);
  window.addEventListener("resize", positionPopup);

  document.addEventListener("input", event => {
    const field = event.target;
    if (field.hasAttribute("data-choice-search")) {
      filterChoices(field.closest(".config-picker-panel"));
      positionPopup();
      return;
    }
    if (!field.dataset.configKey) return;
    field.removeAttribute("aria-invalid");
    const error = field.closest("form")?.querySelector('[data-config-error="' + CSS.escape(field.dataset.configKey) + '"]');
    if (error) error.textContent = "";
    if (field.type !== "range") return;
    const option = field.dataset.configOptions ? JSON.parse(field.dataset.configOptions)[Number(field.value)] : null;
    const caption = option?.label ?? rangeCaption(field.value, field.dataset.configUnit);
    field.setAttribute("aria-valuetext", caption);
    field.closest(".widget-config-range").querySelector("output").textContent = caption;
    if (option) field.nextElementSibling.value = option.value;
  });
  function dismiss(trigger) {
    if (active?.trigger === trigger) closePopup(true);
  }

  return { render, setChoices, requestChoices, choiceDependency, dismiss };
})();
