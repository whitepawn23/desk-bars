"use strict";

/** Renders and saves inline TransMilenio selections using the shared widget form controls. */
function createBarRoutes({ workspace, dialogs, render, escape, widgetDimensionControls }) {
  const drafts = new Map();
  const awaiting = new Set();
  const widgetId = "transmilenio";

  /** Shows each saved route and the optional unsaved route for the active bar. */
  function renderRoutes(bar, widget) {
    const draftId = routeFormId(bar.id);
    const instances = (bar.widgetInstances ?? []).filter(instance => instance.widgetId === widget.id);
    const cards = instances.map(instance => routeCard(bar, widget, instance));
    if (drafts.has(draftId)) cards.push(routeCard(bar, widget));
    return '<div class="bar-clocks">' + cards.join("") +
      '<button type="button" class="button ghost add-clock" data-action="addTransitRoute"><span class="plus-icon" aria-hidden="true"></span>Agregar ruta</button></div>';
  }

  /** Names a form consistently across editor refreshes. */
  function routeFormId(barId, instanceId) {
    return "transit-" + barId + "-" + (instanceId ?? "new");
  }

  /** Renders Route and Stop with separate labels instead of a concatenated caption. */
  function routeCard(bar, widget, instance) {
    const id = routeFormId(bar.id, instance?.id);
    const values = drafts.get(id)?.values ?? instance?.settings ?? {};
    const route = instance?.settings.route ?? "";
    const prefix = route + " · ";
    const labels = drafts.get(id)?.labels ??
      { route, stop: instance?.label?.startsWith(prefix) ? instance.label.slice(prefix.length) : "" };
    const fields = widget.settings.filter(field => field.perInstance).map((field, index) =>
      configurationControls.render({
        ...field, value: values[field.key] ?? field.value, selectedLabel: labels[field.key],
        placeholder: field.key === "route" ? "Selecciona una ruta" : "Selecciona un paradero"
      }, id + "-" + index)).join("");
    const key = widget.id + ":" + instance?.id;
    const label = escape(instance?.label ?? widget.name);
    const footer = instance
      ? widgetDimensionControls(bar, escape(key), label, bar.widgetScales[key] ?? 100) +
        '<button type="button" class="button ghost clock-remove" data-action="removeWidgetInstance" data-instance="' +
        escape(instance.id) + '" aria-label="Quitar ' + label + '">Quitar</button>'
      : '<button type="button" class="button ghost clock-remove" data-action="cancelTransitRoute">Cancelar</button>';
    return '<form id="' + id + '" class="bar-clock transit-instance" data-inline-widget="' + widgetId + '" data-bar-id="' +
      bar.id + '" data-instance="' + escape(instance?.id) + '"' + (values.stop && !labels.stop ? ' data-resolve-stop' : "") +
      ' novalidate><div class="transit-fields">' + fields +
      '</div><small class="widget-config-error" data-config-error="" role="alert"></small><div class="clock-controls">' +
      footer + '</div></form>';
  }

  /** Creates an inline draft before a route and stop have been selected. */
  function add(bar) {
    if (!bar) return;
    const id = routeFormId(bar.id);
    if (!drafts.has(id)) drafts.set(id, { values: {}, labels: {} });
    render();
    const trigger = document.getElementById(id)?.querySelector('[data-config-key="route"]');
    trigger?.scrollIntoView({ block: "nearest" });
    trigger?.click();
  }

  /** Discards an unfinished new route. */
  function cancel(button) {
    const form = button.closest("[data-inline-widget]");
    if (awaiting.has(form.id)) return;
    drafts.delete(form.id);
    render();
    workspace.querySelector('[data-action="addTransitRoute"]')?.focus({ preventScroll: true });
  }

  /** Resolves the visible stop name for assignments saved without a stop caption. */
  function resolveSavedStops() {
    for (const trigger of workspace.querySelectorAll('[data-resolve-stop] [data-config-key="stop"]'))
      configurationControls.requestChoices(trigger);
  }

  /** Saves a pair only after both fields are populated, keeping pending edits local to the card. */
  function saveSelection(event) {
    const trigger = event.target;
    const form = trigger.closest('[data-inline-widget="transmilenio"]');
    if (!form || !trigger.matches("[data-choice-lookup]") || awaiting.has(form.id)) return;
    const values = Object.fromEntries(new FormData(form));
    const labels = Object.fromEntries(Array.from(form.querySelectorAll("[data-choice-lookup]"),
      field => [field.dataset.configKey, field.querySelector(".config-picker-value").textContent]));
    drafts.set(form.id, { values, labels });
    if (!values.route || !values.stop) return;

    const barId = Number(form.dataset.barId);
    const instanceId = form.dataset.instance || undefined;
    awaiting.add(form.id);
    form.setAttribute("aria-busy", "true");
    for (const picker of form.querySelectorAll("[data-choice-lookup]")) picker.disabled = true;
    dialogs.saveInline({ barId, widgetId, instanceId, value: values, label: labels.route + " · " + labels.stop }, errors => {
      awaiting.delete(form.id);
      if (!Object.keys(errors).length) drafts.delete(form.id);
      const current = document.getElementById(form.id);
      if (!current) return;
      current.removeAttribute("aria-busy");
      for (const picker of current.querySelectorAll("[data-choice-lookup]")) picker.disabled = false;
      dialogs.showFieldErrors(current, errors);
      if (instanceId && document.activeElement === document.body)
        current.querySelector('[data-config-key="stop"]').focus({ preventScroll: true });
    });
  }

  workspace.addEventListener("input", saveSelection);
  workspace.addEventListener("submit", event => {
    if (event.target.matches("[data-inline-widget]")) event.preventDefault();
  });

  return {
    render: renderRoutes,
    resolveSavedStops,
    add,
    cancel,
    forget(barId, instanceId) { drafts.delete(routeFormId(barId, instanceId)); }
  };
}
