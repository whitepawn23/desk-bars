"use strict";

/** Manages the clocks and searchable time zone picker in the bar editor. */
function createBarClockEditor({ workspace, send, activeBar, findWidget, escape, toggle, colorPicker, widgetDimensionControls }) {
  const picker = document.querySelector("#clock-zone-picker");
  const search = picker.querySelector("input");
  const options = picker.querySelector("[role=group]");
  const empty = picker.querySelector("[data-clock-empty]");
  let selection;

  /** Renders the clocks for one widget assignment, with each clock's own settings. */
  function render(bar, widget) {
    const zones = new Map(widget.clockZones.map(zone => [zone.value, zone.label]));
    const clocks = (bar.clocks ?? []).filter(clock => clock.widgetId === widget.id);
    return '<div class="bar-clocks" data-clock-widget="' + escape(widget.id) + '">' +
      clocks.map(clock => renderClock(bar, clock, zones, widget)).join("") +
      '<button type="button" class="button ghost add-clock" data-clock-open aria-haspopup="dialog" aria-controls="clock-zone-picker" aria-expanded="false">' +
      '<span class="plus-icon" aria-hidden="true"></span>Agregar reloj</button></div>';
  }

  /** Renders a saved clock's zone selector, label color, scale, and seconds setting. */
  function renderClock(bar, clock, zones, widget) {
    const zone = zones.get(clock.zone) ?? "Selecciona una zona horaria";
    const label = escape(zone);
    const id = widget.id + ":" + clock.id;
    const scale = bar.widgetScales[id] ?? clock.scale;
    return '<div class="bar-clock" data-clock-id="' + escape(clock.id) + '">' +
      '<button class="field position-trigger clock-zone-trigger" type="button" data-clock-open aria-haspopup="dialog" aria-controls="clock-zone-picker" ' +
      'aria-expanded="false" aria-label="Zona horaria de ' + label + '"><span>' + label + '</span><span class="position-chevron" aria-hidden="true"></span></button>' +
      '<div class="clock-controls">' + widgetDimensionControls(bar, escape(id), label, scale) +
      '<div class="clock-color"><span>Color</span>' + colorPicker.trigger(clock.color ?? widget.accent, "Color del texto de " + zone, true) + '</div>' +
      (widget.clockSupportsSeconds ? toggle("Segundos", '<input type="checkbox" data-clock-property="seconds" aria-label="Mostrar segundos en ' +
        label + '"' + (clock.showSeconds ? " checked" : "") + '>') : "") +
      '<button type="button" class="button ghost clock-remove" data-clock-remove aria-label="Quitar reloj de ' + label + '">Quitar</button></div></div>';
  }

  /** Normalizes accents and separators for matching city names or IANA zone IDs. */
  function searchKey(value) {
    return value.normalize("NFD").replace(/\p{Diacritic}/gu, "").toLowerCase().replaceAll("_", " ");
  }

  /** Updates the options when the user types inside the picker. */
  function updateOptions() {
    if (!selection) return;
    const terms = searchKey(search.value.trim()).split(/\s+/).filter(Boolean);
    const matches = selection.choices.filter(zone => {
      const text = searchKey(zone.label + " " + zone.value);
      return terms.every(term => text.includes(term));
    });
    options.innerHTML = matches.map(zone => {
      const selected = zone.value === selection.zone;
      return '<button type="button" class="position-option clock-zone-option" data-picker-value="' + escape(zone.value) +
        '" aria-pressed="' + selected + '"><span>' + escape(zone.label) + '</span><small>' +
        escape(zone.subtitle ?? zone.value) + '</small></button>';
    }).join("");
    empty.textContent = selection.empty;
    empty.hidden = matches.length > 0;
    options.scrollTop = 0;
  }

  /** Anchors the popup to its button and keeps it within the viewport. */
  function positionPicker() {
    if (!selection) return;
    const rect = selection.trigger.getBoundingClientRect();
    const width = Math.min(Math.max(295, rect.width), innerWidth - 20);
    picker.style.width = width + "px";
    picker.style.left = Math.max(10, Math.min(rect.left, innerWidth - width - 10)) + "px";
    const roomBelow = innerHeight - rect.bottom;
    const top = roomBelow >= picker.offsetHeight + 12 || rect.top < picker.offsetHeight + 12
      ? rect.bottom + 5 : rect.top - picker.offsetHeight - 5;
    picker.style.top = Math.max(10, Math.min(top, innerHeight - picker.offsetHeight - 10)) + "px";
  }

  /** Opens the anchored picker with the choices and commit action supplied by its control. */
  function openPicker(trigger, config) {
    if (selection?.trigger === trigger) return close();
    close(false);
    selection = { trigger, ...config };
    picker.setAttribute("aria-label", config.title);
    search.setAttribute("aria-label", config.searchLabel);
    search.placeholder = config.placeholder;
    options.setAttribute("aria-label", config.optionsLabel);
    search.value = "";
    updateOptions();
    trigger.setAttribute("aria-expanded", "true");
    picker.showPopover();
    positionPicker();
    search.focus();
  }

  /** Closes the current picker and restores focus to the trigger when appropriate. */
  function close(restoreFocus = true) {
    if (!selection) return;
    const { trigger } = selection;
    selection = undefined;
    picker.hidePopover();
    trigger.setAttribute("aria-expanded", "false");
    if (restoreFocus) trigger.focus({ preventScroll: true });
  }

  workspace.addEventListener("click", event => {
    const button = event.target.closest("[data-clock-open],[data-clock-remove],.bar-clock [data-color-open]");
    if (!button) return;
    const bar = activeBar();
    const widget = findWidget(button.closest("[data-clock-widget]").dataset.clockWidget);
    const clockId = button.closest("[data-clock-id]")?.dataset.clockId;
    if (!bar || !widget?.clockZones?.length) return;
    const clock = bar.clocks?.find(item => item.id === clockId);
    if (button.hasAttribute("data-color-open") && clock) {
      colorPicker.open({
        title: "Color del texto del reloj", value: clock.color ?? widget.accent,
        commit: value => send("editBarClock", { barId: bar.id, widgetId: widget.id, clockId, property: "color", value })
      });
      return;
    }
    if (button.hasAttribute("data-clock-remove")) {
      send("editBarClock", { barId: bar.id, widgetId: widget.id, clockId, property: "remove" });
      return;
    }
    openPicker(button, {
      title: "Seleccionar una zona horaria", searchLabel: "Buscar zonas horarias", placeholder: "Buscar ciudades o zonas horarias…",
      optionsLabel: "Zonas horarias", empty: "No se encontraron zonas horarias.", zone: clock?.zone,
      choices: widget.clockZones.map(zone => zone.value === "local" ? { ...zone, subtitle: "Zona horaria de Windows" } : zone),
      commit: value => send("editBarClock", { barId: bar.id, widgetId: widget.id, clockId: clock?.id,
        property: clock ? "zone" : "add", value })
    });
  });

  workspace.addEventListener("change", event => {
    const field = event.target;
    if (field.dataset.clockProperty === "seconds")
      sendClockProperty(field, field.checked);
  });

  /** Sends a setting for the clock represented by this control on the active bar. */
  function sendClockProperty(field, value) {
    const bar = activeBar();
    if (!bar) return;
    const widgetId = field.closest("[data-clock-widget]").dataset.clockWidget;
    const clockId = field.closest("[data-clock-id]").dataset.clockId;
    send("editBarClock", { barId: bar.id, widgetId, clockId, property: field.dataset.clockProperty, value });
  }

  search.addEventListener("input", () => {
    updateOptions();
    positionPicker();
  });
  picker.addEventListener("click", event => {
    const button = event.target.closest("[data-picker-value]");
    if (!button || !selection) return;
    const { commit } = selection;
    close();
    commit(button.dataset.pickerValue);
  });

  picker.addEventListener("keydown", event => {
    if (event.key === "Escape") {
      event.preventDefault();
      close();
      return;
    }
    if (event.target === search && event.key === "Enter") {
      event.preventDefault();
      options.firstElementChild?.click();
      return;
    }
    if (event.key !== "ArrowDown" && event.key !== "ArrowUp") return;
    event.preventDefault();
    const next = event.key === "ArrowDown" ? event.target.nextElementSibling : event.target.previousElementSibling;
    if (event.target === search) (event.key === "ArrowDown" ? options.firstElementChild : options.lastElementChild)?.focus();
    else if (next) next.focus();
    else search.focus();
  });

  document.addEventListener("pointerdown", event => {
    if (selection && !picker.contains(event.target) && !selection.trigger.contains(event.target)) close(false);
  });
  workspace.addEventListener("scroll", positionPicker);
  window.addEventListener("resize", positionPicker);
  return { render, close, openPicker };
}
