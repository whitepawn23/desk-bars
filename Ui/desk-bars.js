"use strict";

const bridge = window.chrome?.webview;
const workspace = document.querySelector("#workspace");
const barList = document.querySelector("#bar-list-rows");
const barHighlight = createBarListHighlight(document.querySelector("#bar-list"), barList,
  document.querySelector("#bar-list-highlight"));
const toast = document.querySelector("#toast");
const placements = [[0, "Left edge"], [4, "Right edge"], [3, "Floating"]];
const placementLabels = new Map(placements);
let state;
let tab = "Layout";
let toastTimeout;
let draggedWidget;
let reorderingWidgets = false;
let renderedDashboard = false;
const widgetSearch = {
  library: { draft: "", query: "", expanded: new Set() },
  assignments: { draft: "", query: "", expanded: new Set() }
};

const escape = value => String(value ?? "").replace(/[&<>"']/g, char =>
  ({ "&": "&amp;", "<": "&lt;", ">": "&gt;", '"': "&quot;", "'": "&#39;" })[char]);
const color = value => /^#[0-9a-f]{6}$/i.test(value) ? value : "#A7BCFA";
const send = (action, data = {}) => bridge?.postMessage({ action, ...data });
const activeBar = () => state?.bars.find(bar => bar.id === state.selectedId);
const colorPicker = createColorPicker(escape);
const barClockEditor = createBarClockEditor({
  workspace, send, activeBar, findWidget: id => state?.widgets.find(widget => widget.id === id), escape, toggle, colorPicker, widgetDimensionControls
});

/** Builds a button that dispatches a dashboard command. */
function button(title, action, variant = "secondary", extra = "") {
  return '<button class="button ' + variant + '" data-action="' + action + '" ' + extra + ">" + title + "</button>";
}

/** Associates a switch control with its visible label. */
function toggle(label, input, className = "") {
  return '<label class="toggle' + (className ? " " + escape(className) : "") + '">' + input + "<span>" + escape(label) + "</span></label>";
}

/** Builds a switch for a saved bar property. */
function fieldToggle(label, property, checked) {
  return toggle(label, '<input type="checkbox" data-property="' + property + '"' + (checked ? " checked" : "") + ">");
}

/** Makes a dashboard error available to the user and assistive technology. */
function warning(message) {
  return message ? '<p class="error" role="status">' + escape(message) + "</p>" : "";
}

/** Updates the dashboard from its latest state while preserving active edits. */
function render() {
  if (!state) return;
  const bar = activeBar();
  const priorBars = renderedDashboard ? captureDashboardList(barList, "data-id") : null;
  const priorOrder = reorderingWidgets && workspace.querySelector("[data-sort-widget]")
    ? captureDashboardList(workspace, "data-sort-widget") : null;
  const focusedBar = document.activeElement?.closest(".bar-link")?.dataset.id;
  document.querySelector("#library").setAttribute("aria-current", bar ? "false" : "page");
  reconcileBarLinks(barList, state.bars.map(renderBarLink).join(""));
  animateDashboardList(priorBars, barList, "data-id");
  barHighlight.update(state.selectedId);
  if (focusedBar)
    barList.querySelector('[data-id="' + CSS.escape(focusedBar) + '"]')?.focus({ preventScroll: true });
  renderedDashboard = true;
  document.querySelector("#app-version").textContent = state.version ? "v" + state.version : "";
  const focusedWidget = document.activeElement?.dataset.widgetGrip;
  const focusedLayout = document.activeElement?.matches("[data-layout-trigger], #bar-height, #reset-bar-height")
    ? document.activeElement.id : null;
  const focusedName = document.activeElement?.id === "bar-name-button";
  const focusedPicker = document.activeElement?.matches("[data-inline-widget] [data-config-picker]") ? document.activeElement.id : null;
  const focusedConfig = document.activeElement?.matches(".widget-config-button") ? document.activeElement.dataset.widget : null;
  const focusedSearch = document.activeElement?.closest("[data-widget-search]");
  const searchControl = focusedSearch ? document.activeElement : null;
  const template = document.createElement("template");
  template.innerHTML = bar ? renderBar(bar) : renderLibrary();
  if (workspace.innerHTML !== template.innerHTML) {
    draggedWidget = null;
    barClockEditor.close(false);
    workspace.replaceChildren(template.content);
    barRoutes.resolveSavedStops();
  }
  if (priorOrder && workspace.querySelector("[data-sort-widget]"))
    animateDashboardList(priorOrder, workspace, "data-sort-widget");
  if (focusedWidget) {
    workspace.querySelector('[data-widget-grip="' + CSS.escape(focusedWidget) + '"]')?.focus({ preventScroll: true });
  }
  if (focusedLayout) document.getElementById(focusedLayout)?.focus({ preventScroll: true });
  if (focusedName) workspace.querySelector("#bar-name-button")?.focus({ preventScroll: true });
  if (focusedPicker) document.getElementById(focusedPicker)?.focus({ preventScroll: true });
  if (focusedConfig) {
    workspace.querySelector('.widget-config-button[data-widget="' + CSS.escape(focusedConfig) + '"]')?.focus({ preventScroll: true });
  }
  if (searchControl) {
    const replacement = workspace.querySelector(
      '[data-widget-search="' + focusedSearch.dataset.widgetSearch + '"] ' + searchControl.tagName
    );
    replacement?.focus({ preventScroll: true });
    if (replacement?.tagName === "INPUT") {
      replacement.setSelectionRange(searchControl.selectionStart, searchControl.selectionEnd);
    }
  }
  if (state.notice) {
    toast.textContent = state.notice;
    toast.hidden = false;
    clearTimeout(toastTimeout);
    toastTimeout = setTimeout(() => { toast.hidden = true; }, 3200);
  }
}

/** Renders a navigation row with the bar's display count and desktop position. */
function renderBarLink(item) {
  const count = item.widgetCount ?? item.widgetIds?.length ?? 0;
  const id = item.id;
  const name = escape(item.name);
  const position = placementLabels.get(item.placement) ?? "Floating";
  const details = state.loadingWidgets ? "Loading widgets…" :
    count + (count === 1 ? " widget" : " widgets") + " · " + escape(position);
  return '<button class="bar-link" data-action="selectBar" data-id="' + id +
    '" aria-describedby="bar-details-' + id + '" aria-current="' +
    (id === state.selectedId ? "page" : "false") + '"><span class="bar-icon" aria-hidden="true"></span>' +
    '<span class="bar-link-text"><span class="bar-link-name">' + name + '</span><small class="bar-link-details" id="bar-details-' +
    id + '">' + details + '</small></span></button>';
}

/** Renders the selected bar and its active configuration tab. */
function renderBar(bar) {
  const tabs = ["Layout", "Widgets"].map(name =>
    '<button class="tab" role="tab" data-tab="' + name + '" aria-selected="' + (name === tab) + '">' +
    name + "</button>").join("");
  const content = tab === "Widgets" ? renderWidgetSearch("assignments", renderAssignments(bar)) : renderLayout(bar);
  const trashIcon = '<svg class="trash-icon" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="1.8" stroke-linecap="round" stroke-linejoin="round" aria-hidden="true"><path d="M3 6h18M8 6V4h8v2M5 6l1 14h12l1-14M10 10v6m4-6v6"/></svg>';
  return '<header class="page-head"><h1 class="bar-heading">' + barNameButton(bar.name) + '</h1>' +
    '<div class="actions">' + button(trashIcon + "Remove bar", "requestRemoveBar", "danger-ghost", 'aria-haspopup="dialog"') +
    '</div></header><div class="tabs" role="tablist" aria-label="Bar settings">' +
    tabs + '</div><section role="tabpanel" aria-label="' + tab + '">' + content + "</section>";
}

/** Renders the control used to rename the selected bar inline. */
function barNameButton(name) {
  return '<button type="button" id="bar-name-button" class="bar-name-button" aria-label="Rename ' +
    escape(name) + '">' + escape(name) + '</button>';
}

/** Replaces the title with an inline editor and handles commit and cancel. */
function editBarName(button, bar) {
  const heading = button.parentElement;
  const input = document.createElement("input");
  input.className = "bar-name-input";
  input.type = "text";
  input.maxLength = 64;
  input.setAttribute("aria-label", "Bar name");
  input.value = bar.name;
  button.replaceWith(input);
  let editing = true;

  /** Closes the inline editor and submits a changed name when requested. */
  function finish(name, focus) {
    if (!editing || !input.isConnected) return;
    editing = false;
    heading.innerHTML = barNameButton(name);
    if (focus) heading.firstElementChild.focus({ preventScroll: true });
  }

  input.addEventListener("keydown", event => {
    if (event.key === "Enter") {
      event.preventDefault();
      const name = input.value.trim();
      if (!name) {
        input.select();
        return;
      }
      finish(name, true);
      if (name !== bar.name) send("renameBar", { barId: bar.id, name });
    } else if (event.key === "Escape") {
      event.preventDefault();
      finish(bar.name, true);
    }
  });
  input.addEventListener("blur", () => finish(bar.name, false));
  input.focus({ preventScroll: true });
  input.setSelectionRange(input.value.length, input.value.length);
}

/** Renders the selected bar's placement, height, presentation, and colors together. */
function renderLayout(bar) {
  const floating = bar.placement === 3;
  return '<div class="stack"><section class="card layout-grid">' +
    renderLayoutPicker("position", "Position", "placement", placements, bar.placement, "Floating") +
    (floating ? '<div class="layout-toggles">' + fieldToggle("Lock position", "locked", bar.locked) +
      fieldToggle("Allow over taskbar", "allowTaskbarOverlay", bar.allowTaskbarOverlay) + '</div>' : renderMonitorPicker(bar)) +
    renderBarHeight(bar) + '</section>' + renderBarAppearance(bar) + '</div>';
}

/** Renders a connected display choice and shows when a saved display is temporarily unavailable. */
function renderMonitorPicker(bar) {
  const displays = state.monitors ?? [];
  const preferred = displays.find(display => display.id === bar.monitorId);
  const selected = preferred ?? displays.find(display => display.isPrimary) ?? displays[0];
  const options = displays.map(display => [display.id, "Monitor " + display.number + " · " +
    display.width + " × " + display.height + (display.isPrimary ? " · Primary" : "")]);
  const fallback = bar.monitorId && !preferred && selected
    ? '<small class="quiet monitor-fallback" id="monitor-fallback">Saved monitor disconnected. Using Monitor ' +
      selected.number + '.</small>' : "";
  return renderLayoutPicker("monitor", "Monitor", "monitorId", options, selected?.id, "No monitors available", fallback);
}

/** Provides the same menu and keyboard controls for placement and display selection. */
function renderLayoutPicker(id, title, property, entries, value, placeholder, hint = "") {
  const selected = entries.find(([key]) => key === value)?.[1] ?? placeholder;
  const options = entries.map(([key, label]) =>
    '<button type="button" role="option" tabindex="-1" class="position-option" data-layout-value="' + escape(key) +
    '" aria-selected="' + (key === value) + '">' + escape(label) + "</button>").join("");
  return '<div class="position-picker" data-layout-picker="' + property + '">' +
    '<span class="field-label" id="' + id + '-label">' + title + '</span><button type="button" class="field position-trigger" id="' +
    id + '-button" data-layout-trigger aria-expanded="false" aria-haspopup="listbox" aria-controls="' + id +
    '-options" aria-labelledby="' + id + '-label ' + id + '-value"' +
    (hint ? ' aria-describedby="' + id + '-fallback"' : "") + (entries.length ? "" : " disabled") +
    '><span id="' + id + '-value" class="config-picker-value">' + escape(selected) +
    '</span><span class="position-chevron" aria-hidden="true"></span></button><div class="position-menu" id="' +
    id + '-options" role="listbox" aria-labelledby="' + id + '-label" hidden>' + options + '</div>' + hint + '</div>';
}

/** Renders the whole-bar height slider and its Auto reset. */
function renderBarHeight(bar) {
  const label = bar.height == null ? "Auto" : bar.height + " px";
  return '<div class="size-line bar-height-line"><label for="bar-height">Height</label>' +
    '<input type="range" id="bar-height" min="36" max="720" value="' + (bar.height ?? bar.autoHeight ?? 36) +
    '" aria-valuetext="' + label + '"><button type="button" id="reset-bar-height" class="button ghost widget-dimension-reset" ' +
    'aria-label="' + label + '; restore automatic bar height" data-tooltip="Restore automatic bar height">' + label + '</button></div>';
}

/** Updates the running bar and keeps the editor label in sync during a drag. */
function updateBarHeight(bar, input, height) {
  bar.height = height;
  const label = height == null ? "Auto" : height + " px";
  input.value = height ?? bar.autoHeight ?? 36;
  input.setAttribute("aria-valuetext", label);
  input.nextElementSibling.textContent = label;
  send("setBar", { barId: bar.id, property: "height", value: height, live: true });
}

/** Opens or closes a layout menu and optionally restores focus to its trigger. */
function setLayoutMenu(picker, open, returnFocus = false) {
  const trigger = picker.querySelector("[data-layout-trigger]");
  const menu = picker.querySelector('[role="listbox"]');
  trigger.setAttribute("aria-expanded", String(open));
  menu.hidden = !open;
  if (open) (menu.querySelector('[aria-selected="true"]') ?? menu.firstElementChild)?.focus();
  else if (returnFocus) trigger.focus({ preventScroll: true });
}

/** Renders the slider and numeric input for a saved appearance property. */
function rangeLine(label, property, value, min, max) {
  const number = '<input class="field" type="number" id="' + property + '-number" aria-label="' + label +
    ' value" min="' + min + '" max="' + max + '" value="' + value + '" data-property="' + property + '">';
  return '<div class="size-line"><label for="' + property + '-slider">' + label + "</label>" +
    '<input id="' + property + '-slider" type="range" min="' + min + '" max="' + max + '" value="' + value +
    '" data-property="' + property + '">' + number + '</div>';
}

/** Resolves the automatic width at the current scale, within the slider range. */
function autoWidgetWidth(bar, tileId, scale) {
  const metrics = bar.widgetWidthMetrics?.[tileId];
  return Math.max(64, Math.min(600, Math.round(metrics ? metrics.content * scale / 100 + metrics.padding : 160)));
}

/** Renders the two sliders and their reset controls. */
function widgetDimensionControls(bar, tileId, name, scale) {
  const width = bar.widgetWidths?.[tileId];
  const position = width ?? autoWidgetWidth(bar, tileId, scale);
  const savedAlignment = bar.widgetAlignments?.[tileId];
  const alignment = savedAlignment === 0 || savedAlignment === "Center" ? "center" :
    savedAlignment === 2 || savedAlignment === "End" ? "end" : "start";
  const alignmentControl = '<div class="widget-alignment"><span>Content alignment</span>' +
    '<div class="alignment-segment" role="group" aria-label="Content alignment for ' + name + '" ' +
    'data-align-group="' + tileId + '" data-selected-index="' + (alignment === "start" ? 0 : alignment === "center" ? 1 : 2) +
    '" style="--hover-index:' + (alignment === "start" ? 0 : alignment === "center" ? 1 : 2) + '">' +
    '<span class="alignment-hover-bubble" aria-hidden="true"></span>' +
    alignmentButton(tileId, "start", "Left", "M3 5h18M3 9h12M3 13h15M3 17h9", alignment === "start") +
    alignmentButton(tileId, "center", "Center", "M3 5h18M6 9h12M4 13h16M7 17h10", alignment === "center") +
    alignmentButton(tileId, "end", "Right", "M3 5h18M9 9h12M6 13h15M12 17h9", alignment === "end") + '</div></div>';
  return '<div class="widget-dimensions"><div class="widget-dimension"><span>Scale</span>' +
    '<input type="range" min="50" max="150" value="' + scale + '" data-tile-scale="' + tileId +
    '" aria-label="Scale for ' + name + '" aria-valuetext="' + scale + '%">' +
    '<button type="button" class="button ghost widget-dimension-reset" data-reset-tile-scale' +
    ' aria-label="Restore scale to 100% for ' + name + '" data-tooltip="Restore scale to 100%">' + scale + '%</button></div>' +
    '<div class="widget-dimension"><span>Width</span><input type="range" min="64" max="600" value="' + position +
    '" data-tile-width="' + tileId + '" aria-label="Width for ' + name + '" aria-valuetext="' +
    (width == null ? "Auto" : width + " px") + '"><button type="button" class="button ghost widget-dimension-reset" ' +
    'data-reset-tile-width aria-label="Restore automatic width for ' + name + '" data-tooltip="Restore automatic width">' +
    (width == null ? "Auto" : width + " px") + '</button></div>' + alignmentControl + '</div>';
}

/** Renders one accessible, exclusive alignment option using a shared line icon. */
function alignmentButton(tileId, value, label, path, selected) {
  return '<button type="button" class="alignment-option" data-align-option data-tile-align="' + tileId +
    '" data-align-value="' + value + '" aria-label="' + label + '" data-tooltip="' + label +
    '" aria-pressed="' + selected + '"><svg viewBox="0 0 24 22" aria-hidden="true" fill="none" stroke="currentColor" ' +
    'stroke-width="1.8" stroke-linecap="round"><path d="' + path + '"/></svg></button>';
}

/** Displays either the selected width or the automatic position for the current scale. */
function syncWidgetWidth(bar, input, scale) {
  const tileId = input.dataset.tileWidth;
  const width = bar.widgetWidths?.[tileId];
  const label = width == null ? "Auto" : width + " px";
  input.value = width ?? autoWidgetWidth(bar, tileId, scale);
  input.setAttribute("aria-valuetext", label);
  input.nextElementSibling.textContent = label;
}

/** Sends the slider value and keeps the preview and control labels in sync. */
function updateWidgetDimension(bar, input) {
  const value = input.valueAsNumber;
  const group = input.closest(".widget-dimensions");
  const scale = group.querySelector("[data-tile-scale]");
  const width = group.querySelector("[data-tile-width]");
  if (input === width) {
    (bar.widgetWidths ??= {})[width.dataset.tileWidth] = value;
    syncWidgetWidth(bar, width, scale.valueAsNumber);
    send("setWidgetWidth", { barId: bar.id, widgetId: width.dataset.tileWidth, value });
  } else {
    bar.widgetScales[scale.dataset.tileScale] = value;
    scale.nextElementSibling.textContent = value + "%";
    scale.setAttribute("aria-valuetext", value + "%");
    syncWidgetWidth(bar, width, value);
    send("setWidgetScale", { barId: bar.id, widgetId: scale.dataset.tileScale, value });
  }
}

/** Restores the default scale through the same path as a slider edit. */
function resetWidgetScale(button, bar) {
  if (!bar) return;
  const scale = button.previousElementSibling;
  scale.value = 100;
  updateWidgetDimension(bar, scale);
}

/** Returns the tile to its natural width and leaves its scale in place. */
function resetWidgetWidth(button, bar) {
  if (!bar) return;
  const group = button.closest(".widget-dimensions");
  const input = group.querySelector("[data-tile-width]");
  const widgetId = input.dataset.tileWidth;
  if (bar.widgetWidths) delete bar.widgetWidths[widgetId];
  syncWidgetWidth(bar, input, group.querySelector("[data-tile-scale]").valueAsNumber);
  send("setWidgetWidth", { barId: bar.id, widgetId, value: null });
}

/** Formats the heading of a widget row. */
function widgetName(widget, detail, description = "") {
  return '<div class="widget-title"><span class="marker" style="--marker:' + color(widget.accent) +
    '" aria-hidden="true"></span><div class="widget-title-copy"><strong>' + escape(widget.name) + "</strong>" +
    widgetDetails(description, detail) + "</div></div>";
}

/** Renders widget metadata below its heading. */
function widgetDetails(description, detail) {
  return (description ? '<small class="widget-description" data-tooltip="' + escape(description) + '">' +
    escape(description) + "</small>" : "") + (detail ? "<small>" + escape(detail) + "</small>" : "");
}

/** Renders a search field and its current library or assignment results. */
function renderWidgetSearch(scope, rows) {
  return '<form class="widget-search" role="search" data-widget-search="' + scope + '">' +
    '<input type="search" class="field widget-text-field" aria-label="Search widgets" ' +
    'placeholder="Search widgets…" autocomplete="off" value="' + escape(widgetSearch[scope].draft) + '">' +
    '<button type="submit" class="button secondary">Search</button></form>' +
    '<div class="stack" data-widget-results>' + rows + '</div>';
}

/** Groups matching widgets and retains the open categories for the current view. */
function renderWidgetCategories(scope, widgets, renderRow) {
  const search = widgetSearch[scope];
  const categories = new Map();
  for (const widget of widgets) {
    const name = widget.category || "Other";
    const key = name.toLowerCase();
    if (!categories.has(key)) categories.set(key, { name, widgets: [] });
    categories.get(key).widgets.push(widget);
  }
  return [...categories.entries()]
    .sort(([left], [right]) => Number(left === "other") - Number(right === "other") || left.localeCompare(right))
    .map(([key, category]) => {
      const count = category.widgets.length;
      const name = escape(category.name);
      return '<details class="widget-category" data-category="' + escape(key) + '" data-category-scope="' + scope +
        '"' + (search.query || search.expanded.has(key) ? " open" : "") + '>' +
        '<summary><span class="category-name" data-tooltip="' + name +
        '">' + name + '</span><span class="category-count">' + count + (count === 1 ? " widget" : " widgets") +
        '</span><span class="category-chevron" aria-hidden="true"></span></summary><div class="category-widgets">' +
        category.widgets.map(renderRow).join("") + '</div></details>';
    }).join("");
}

/** Filters widgets by normalized search terms. */
function matchingWidgets(widgets, query) {
  if (!query) return widgets;
  const terms = query.toLowerCase().split(/\s+/);
  return widgets.filter(widget => {
    const text = [widget.name, widget.description, widget.file, widget.category ?? "Other"].join(" ").toLowerCase();
    return terms.every(term => text.includes(term));
  });
}

/** Renders the message for a search with no results. */
function emptyWidgetResults() {
  return '<p class="quiet" role="status">No widgets match your search.</p>';
}

/** Lists available widgets and the selected bar's ordered assignments. */
function renderAssignments(bar) {
  const available = state.widgets.filter(widget => widget.enabled);
  const byId = new Map(available.map(widget => [widget.id.toLowerCase(), widget]));
  const assignedIds = new Set(bar.widgetIds.map(id => id.toLowerCase()));
  const assigned = [...assignedIds].map(id => byId.get(id)).filter(Boolean);
  const query = widgetSearch.assignments.query;
  const visible = matchingWidgets(reorderingWidgets ? assigned : available, query);
  const renderRow = widget => {
    const checked = assignedIds.has(widget.id.toLowerCase());
    const id = escape(widget.id);
    const name = escape(widget.name);
    const sortable = reorderingWidgets && checked && assigned.length > 1;
    const grip = sortable ? '<button type="button" class="widget-grip" ' +
      'data-widget-grip="' + id + '" aria-label="Reorder ' + name + '" aria-keyshortcuts="ArrowUp ArrowDown" ' +
      'data-tooltip="Drag or use Up and Down to reorder"><span class="grip-dots" aria-hidden="true"></span></button>' : "";
    const clocks = widget.clockZones?.length;
    const assignmentToggle = clocks || widget.settingsPerBar ? "" : toggle("", '<input type="checkbox" aria-label="' + name +
      '" data-assignment="' + id + '"' + (checked ? " checked" : "") + ">", "assignment-toggle");
    const controls = clocks || widget.settingsPerBar ? "" : '<div class="widget-settings">' +
      (checked ? widgetDimensionControls(bar, id, name, bar.widgetScales[widget.id] ?? 100) : "") + "</div>";
    const assignment = '<div class="card widget-row assignment-row"' + (sortable ? ' data-sort-widget="' + id + '"' : "") +
      '><div class="assignment-title">' + assignmentToggle + grip + widgetName(widget, "", widget.description) + "</div>" + controls + "</div>";
    if (reorderingWidgets) return assignment;
    if (clocks) return assignment + barClockEditor.render(bar, widget);
    return widget.settingsPerBar ? assignment + renderWidgetInstances(bar, widget) : assignment;
  };
  const rows = reorderingWidgets
    ? visible.map(renderRow).join("")
    : renderWidgetCategories("assignments", visible, renderRow);
  const toolbar = assigned.length > 1 || reorderingWidgets
    ? '<div class="widget-order">' + button("Reorder on bar", "widgetOrder", "ghost",
      'type="button" aria-pressed="' + reorderingWidgets + '"') + '</div>'
    : "";
  const empty = query ? emptyWidgetResults() : reorderingWidgets
    ? '<p class="quiet">No widgets are on this bar.</p>'
    : state.loadingWidgets ? '<p class="quiet" role="status">Loading widgets…</p>'
      : '<p class="quiet">Enable a widget in the library to use it on a bar.</p>';
  return toolbar + (rows || empty);
}

/** Renders independently configured instances beneath their widget on the active bar. */
function renderWidgetInstances(bar, widget) {
  if (widget.id === "transmilenio") return barRoutes.render(bar, widget);
  const id = escape(widget.id);
  const rows = (bar.widgetInstances ?? []).filter(item => item.widgetId === widget.id).map(item => {
    const attrs = 'data-widget="' + id + '" data-instance="' + escape(item.id) + '"';
    const label = escape(item.label);
    const key = widget.id + ":" + item.id;
    return '<div class="bar-clock widget-instance"><div class="row"><span class="instance-name" data-tooltip="' + label + '">' + label +
      '</span><div class="actions">' +
      button("Edit", "configureWidgetInstance", "ghost", attrs + ' aria-label="Edit ' + label + '"') +
      button("Remove", "removeWidgetInstance", "ghost", attrs + ' aria-label="Remove ' + label + '"') + '</div></div>' +
      widgetDimensionControls(bar, escape(key), label, bar.widgetScales[key] ?? 100) + '</div>';
  });
  const caption = "Add instance";
  return '<div class="bar-clocks">' + rows.join("") +
    button(caption, "configureWidgetInstance", "ghost", 'data-widget="' + id + '" aria-haspopup="dialog"') + '</div>';
}

/** Builds the widget library view and search. */
function renderLibrary() {
  return '<header class="page-head"><div><h1>Widget library</h1><p>Manage the widgets available to your bars.</p></div><div class="actions">' +
    button("Open folder", "openFolder") + button("New widget", "startWidget", "primary") + "</div></header>" +
    warning(state.error) + renderWidgetSearch("library", renderLibraryRows());
}

/** Builds the grouped rows for the current library search. */
function renderLibraryRows() {
  const query = widgetSearch.library.query;
  const rows = renderWidgetCategories("library", matchingWidgets(state.widgets, query), renderLibraryWidget);
  return rows || (query ? emptyWidgetResults() : state.loadingWidgets
    ? '<p class="quiet" role="status">Loading widgets…</p>'
    : '<p class="quiet">No widgets in the library.</p>');
}

/** Renders one library entry and its available actions. */
function renderLibraryWidget(widget) {
  const detail = widget.file + " · " +
    (widget.assigned ? widget.assigned + (widget.assigned === 1 ? " bar" : " bars") : "Unassigned");
  const controls = '<div class="actions library-widget-actions">' +
    (widget.editable && !widget.clockZones?.length ? button("Edit source", "editWidget", "ghost",
      'data-widget="' + escape(widget.id) + '" aria-label="Edit ' + escape(widget.name) + ' source"') : "") +
    toggle("Enabled", '<input type="checkbox" aria-label="Enable ' + escape(widget.name) +
      '" data-availability="' + escape(widget.id) + '"' + (widget.enabled ? " checked" : "") + ">") + "</div>";
  if (!widget.settings?.some(field => !field.perInstance)) {
    return '<div class="card row widget-row">' + widgetName(widget, detail, widget.description) + controls + "</div>";
  }
  return '<div class="card widget-row configurable-widget-row"><div class="configurable-widget-header">' +
    widgetName(widget, "") + configureWidgetButton(widget) + '</div><div class="row"><div class="configurable-widget-details">' +
    widgetDetails(widget.description, detail) + "</div>" + controls + "</div></div>";
}

/** Creates the configuration trigger for a widget that declares settings. */
function configureWidgetButton(widget) {
  const label = "Configure " + escape(widget.name);
  return '<button type="button" class="icon-button widget-config-button" data-action="configureWidget" data-widget="' +
    escape(widget.id) + '" aria-label="' + label + '" data-tooltip="' + label +
    '" aria-haspopup="dialog" aria-controls="configure-widget">' +
    '<svg aria-hidden="true" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="1.65" stroke-linejoin="round">' +
    '<path d="M10 3h4l.6 2.6 1.8 1 2.6-.7 2 3.4-2 1.8v2l2 1.8-2 3.4-2.6-.7-1.8 1L14 21h-4l-.6-2.6-1.8-1-2.6.7-2-3.4 2-1.8v-2L3 9.1l2-3.4 2.6.7 1.8-1L10 3Z"/>' +
    '<circle cx="12" cy="12" r="3"/></svg></button>';
}

/** Renders the selected bar's presentation and color controls. */
function renderBarAppearance(bar) {
  return '<section class="card stack"><div class="group-head"><h2>Widget presentation</h2>' +
    '<div class="segment presentation-mode" role="group" aria-label="Widget presentation">' +
    '<button type="button" data-presentation="detailed" aria-pressed="' + !bar.compactWidgets + '">Detailed</button>' +
    '<button type="button" data-presentation="compact" aria-pressed="' + bar.compactWidgets + '">Compact</button></div></div>' +
    fieldToggle("Widget separators", "showWidgetSeparators", bar.showWidgetSeparators) + "</section>" +
    colorCard(bar, "Background", "background") + colorCard(bar, "Border", "border") +
    '<section class="card">' + rangeLine("Corners", "cornerRadius", bar.cornerRadius, 0, 20) + "</section>";
}

/** Renders the color picker and opacity for one appearance setting. */
function colorCard(bar, label, key) {
  const property = key + "Color";
  return '<section class="card"><div class="group-head"><h2>' + label + "</h2>" +
    fieldToggle("Show " + key, "show" + label, bar["show" + label]) + '</div><div class="appearance-color" data-appearance-color="' + property + '">' +
    colorPicker.trigger(bar[property], label + " color", true) + '</div>' +
    rangeLine("Opacity", key + "Opacity", bar[key + "Opacity"], 0, 100) + "</section>";
}

/** Starts a draft for the selected bar background or border. */
function editAppearanceColor(button, bar) {
  const property = button.closest("[data-appearance-color]").dataset.appearanceColor;
  const title = property === "backgroundColor" ? "Background color" : "Border color";
  colorPicker.open({
    title, value: bar[property],
    commit: value => send("setBar", { barId: bar.id, property, value })
  });
}

const dashboardDialogs = createDashboardDialogs(send, barId => {
  reorderingWidgets = false;
  send("removeBar", { barId });
});
const barRoutes = createBarRoutes({ workspace, dialogs: dashboardDialogs, render, escape, widgetDimensionControls });

/** Selects an editor tab and restores focus after rendering it. */
function selectEditorTab(name) {
  tab = name;
  render();
  workspace.querySelector("[data-tab='" + tab + "']")?.focus();
}

/** Toggles widget ordering without losing the current search. */
function toggleWidgetOrder() {
  reorderingWidgets = !reorderingWidgets;
  applyWidgetSearch(workspace.querySelector("[data-widget-search]"));
  workspace.querySelector('[data-action="widgetOrder"]')?.focus({ preventScroll: true });
}

/** Sends a navigation command and resets editor state shared by bar and library views. */
function navigateDashboard(action, barId, nextTab) {
  reorderingWidgets = false;
  if (nextTab) tab = nextTab;
  send(action, { barId });
}

const dashboardActions = {
  addBar: (_, bar) => navigateDashboard("addBar", bar?.id ?? 0, "Layout"),
  selectBar: button => navigateDashboard("selectBar", Number(button.dataset.id), "Layout"),
  library: (_, bar) => navigateDashboard("library", bar?.id ?? 0),
  widgetOrder: toggleWidgetOrder,
  openFolder: () => send("openFolder"),
  editWidget: button => send("editWidget", { widgetId: button.dataset.widget }),
  quit: () => send("quit"),
  startWidget: dashboardDialogs.startWidget,
  cancelWidget: dashboardDialogs.cancelWidget,
  configureWidget: button => dashboardDialogs.configureWidget(state?.widgets.find(widget => widget.id === button.dataset.widget)),
  configureWidgetInstance: (button, bar) => {
    if (!bar) return;
    const widget = state.widgets.find(item => item.id === button.dataset.widget);
    const instance = bar.widgetInstances?.find(item => item.id === button.dataset.instance);
    dashboardDialogs.configureWidget(widget, bar.id, instance);
  },
  addTransitRoute: (_, bar) => barRoutes.add(bar),
  cancelTransitRoute: button => barRoutes.cancel(button),
  removeWidgetInstance: (button, bar) => {
    if (!bar) return;
    barRoutes.forget(bar.id, button.dataset.instance);
    send("removeWidgetInstance", { barId: bar.id, instanceId: button.dataset.instance });
  },
  cancelConfig: dashboardDialogs.cancelConfig,
  requestRemoveBar: (_, bar) => dashboardDialogs.requestRemoveBar(bar),
  cancelRemoveBar: dashboardDialogs.cancelRemoveBar,
  confirmRemoveBar: dashboardDialogs.confirmRemoveBar
};

const editorButtonRoutes = [
  ["[data-align-option]", (button, bar) => selectWidgetAlignment(button, bar)],
  ["#reset-bar-height", (button, bar) => bar && updateBarHeight(bar, button.previousElementSibling, null)],
  ["[data-reset-tile-scale]", resetWidgetScale],
  ["[data-reset-tile-width]", resetWidgetWidth],
  ["[data-appearance-color] [data-color-open]", (button, bar) => bar && editAppearanceColor(button, bar)],
  ["[data-tab]", button => selectEditorTab(button.dataset.tab)],
  ["#bar-name-button", (button, bar) => bar && editBarName(button, bar)],
  ["[data-layout-trigger]", button =>
    setLayoutMenu(button.closest("[data-layout-picker]"), button.getAttribute("aria-expanded") !== "true", true)],
  ["[data-layout-value]", (button, bar) => {
    if (!bar) return;
    const picker = button.closest("[data-layout-picker]");
    const property = picker.dataset.layoutPicker;
    const value = property === "placement" ? Number(button.dataset.layoutValue) : button.dataset.layoutValue;
    setLayoutMenu(picker, false, true);
    send("setBar", { barId: bar.id, property, value });
  }],
  ["[data-presentation]", (button, bar) => bar && send("setBar", {
    barId: bar.id, property: "compactWidgets", value: button.dataset.presentation === "compact"
  })],
];

/** Applies and persists a widget's alignment while updating the selected segment immediately. */
function selectWidgetAlignment(button, bar) {
  if (!bar) return;
  const group = button.closest("[data-align-group]");
  const buttons = [...group.querySelectorAll("[data-align-option]")];
  const index = buttons.indexOf(button);
  if (index < 0) return;
  buttons.forEach(option => option.setAttribute("aria-pressed", String(option === button)));
  group.dataset.selectedIndex = String(index);
  send("setWidgetAlignment", {
    barId: bar.id, widgetId: button.dataset.tileAlign,
    value: button.dataset.alignValue === "start" ? "Start" : button.dataset.alignValue === "end" ? "End" : "Center"
  });
}

/** Moves the shared hover bubble to an option without changing the saved selection. */
workspace.addEventListener("pointermove", event => {
  const group = event.target.closest("[data-align-group]");
  const option = event.target.closest("[data-align-option]");
  if (!group || !option || !group.contains(option)) return;
  const index = [...group.querySelectorAll("[data-align-option]")].indexOf(option);
  moveAlignmentBubble(group, index, true);
});

/** Returns the hover bubble to the saved option when the pointer leaves the segmented control. */
workspace.addEventListener("pointerout", event => {
  const group = event.target.closest("[data-align-group]");
  if (!group || group.contains(event.relatedTarget)) return;
  moveAlignmentBubble(group, Number(group.dataset.selectedIndex), false);
});

/** Drives the single animated bubble and briefly rounds its leading edge while it travels. */
function moveAlignmentBubble(group, index, visible) {
  const previous = Number(group.style.getPropertyValue("--hover-index") || group.dataset.selectedIndex);
  const direction = Math.sign(index - previous);
  group.style.setProperty("--hover-index", String(index));
  group.dataset.bubbleVisible = String(visible);
  clearTimeout(group.alignmentBubbleHideTimer);
  if (visible) delete group.dataset.bubbleReturning;
  else group.dataset.bubbleReturning = "true";
  if (!direction || matchMedia("(prefers-reduced-motion: reduce)").matches) {
    delete group.dataset.bubbleDirection;
    delete group.dataset.bubbleMoving;
  } else {
    group.dataset.bubbleDirection = direction > 0 ? "right" : "left";
    group.dataset.bubbleMoving = "true";
    clearTimeout(group.alignmentBubbleTimer);
    group.alignmentBubbleTimer = setTimeout(() => delete group.dataset.bubbleMoving, 350);
  }
  if (!visible) group.alignmentBubbleHideTimer = setTimeout(() => {
    delete group.dataset.bubbleReturning;
    group.dataset.bubbleVisible = "false";
  }, matchMedia("(prefers-reduced-motion: reduce)").matches ? 0 : 420);
}

document.addEventListener("click", event => {
  const button = event.target.closest("button");
  if (!button) return;
  const action = button.dataset.action;
  const handler = Object.hasOwn(dashboardActions, action)
    ? dashboardActions[action]
    : editorButtonRoutes.find(([selector]) => button.matches(selector))?.[1];
  handler?.(button, activeBar());
});

document.addEventListener("pointerdown", event => {
  const current = event.target.closest("[data-layout-picker]");
  for (const picker of workspace.querySelectorAll("[data-layout-picker]")) {
    if (picker !== current) setLayoutMenu(picker, false);
  }
});

workspace.addEventListener("focusout", event => {
  const picker = event.target.closest("[data-layout-picker]");
  if (picker && !picker.contains(event.relatedTarget)) setLayoutMenu(picker, false);
});

workspace.addEventListener("keydown", event => {
  const picker = event.target.closest("[data-layout-picker]");
  if (!picker) return;
  const key = event.key;
  const trigger = picker.querySelector("[data-layout-trigger]");
  if (key === "Escape" && trigger.getAttribute("aria-expanded") === "true") {
    event.preventDefault();
    setLayoutMenu(picker, false, true);
  } else if (event.target === trigger && (key === "ArrowDown" || key === "ArrowUp")) {
    event.preventDefault();
    setLayoutMenu(picker, true);
  } else if (event.target.matches("[data-layout-value]") && ["ArrowUp", "ArrowDown", "Home", "End"].includes(key)) {
    event.preventDefault();
    const options = [...event.target.parentElement.children];
    const index = options.indexOf(event.target);
    const next = key === "Home" ? 0 : key === "End" ? options.length - 1 :
      Math.max(0, Math.min(options.length - 1, index + (key === "ArrowDown" ? 1 : -1)));
    options[next].focus();
  }
});

document.addEventListener("input", event => {
  const el = event.target;
  const bar = activeBar();
  if (el.id === "bar-height") {
    if (bar) updateBarHeight(bar, el, el.valueAsNumber);
    return;
  }
  if (el.matches("[data-tile-scale], [data-tile-width]")) {
    if (bar) updateWidgetDimension(bar, el);
    return;
  }
  if (el.type !== "range" || !bar || !el.dataset.property) return;
  const paired = document.getElementById(el.dataset.property + "-number");
  if (paired) paired.value = el.value;
  send("setBar", { barId: bar.id, property: el.dataset.property, value: Number(el.value), live: true });
});

/** Applies the submitted search to the current view. */
function applyWidgetSearch(form) {
  const scope = form.dataset.widgetSearch;
  const search = widgetSearch[scope];
  search.query = search.draft.trim();
  draggedWidget = null;
  form.nextElementSibling.innerHTML = scope === "library" ? renderLibraryRows() : renderAssignments(activeBar());
  if (scope === "assignments") barRoutes.resolveSavedStops();
}

workspace.addEventListener("input", event => {
  const form = event.target.closest("[data-widget-search]");
  if (!form) return;
  const search = widgetSearch[form.dataset.widgetSearch];
  search.draft = event.target.value;
  if (!search.draft.trim() && search.query) applyWidgetSearch(form);
});

workspace.addEventListener("submit", event => {
  if (!event.target.hasAttribute("data-widget-search")) return;
  event.preventDefault();
  widgetSearch[event.target.dataset.widgetSearch].draft = event.target.querySelector("input").value;
  applyWidgetSearch(event.target);
});

workspace.addEventListener("toggle", event => {
  const category = event.target;
  if (!category.matches("[data-category-scope]")) return;
  const search = widgetSearch[category.dataset.categoryScope];
  if (search.query) return;
  if (category.open) search.expanded.add(category.dataset.category);
  else search.expanded.delete(category.dataset.category);
}, true);

document.addEventListener("change", event => {
  const el = event.target;
  const bar = activeBar();
  if (el.dataset.availability) {
    send("enableWidget", { widgetId: el.dataset.availability, value: el.checked });
    return;
  }
  if (!bar) return;
  if (el.dataset.assignment) {
    send("assignWidget", { barId: bar.id, widgetId: el.dataset.assignment, value: el.checked });
    return;
  }
  if (!el.dataset.property) return;
  const value = el.type === "checkbox" ? el.checked : Number(el.value);
  if (typeof value === "number" && el.type === "number" && (!el.value || !el.checkValidity())) {
    el.reportValidity();
    return;
  }
  send("setBar", { barId: bar.id, property: el.dataset.property, value });
});

/** Sends a relative assignment move to the host. */
function moveWidget(source, target, after) {
  const bar = activeBar();
  if (!bar || !target?.dataset.sortWidget || source === target) return;
  send("moveWidget", {
    barId: bar.id, widgetId: source.dataset.sortWidget, targetWidgetId: target.dataset.sortWidget, after
  });
}

/** Clears the active widget drop indicator. */
function clearWidgetDrop() {
  workspace.querySelector("[data-widget-drop]")?.removeAttribute("data-widget-drop");
}

/** Finds the widget row and insertion side under the pointer. */
function widgetDropAt(event) {
  const target = document.elementFromPoint(event.clientX, event.clientY)?.closest("[data-sort-widget]");
  if (!target || target === draggedWidget.source) return null;
  const bounds = target.getBoundingClientRect();
  return { target, after: event.clientY >= bounds.top + bounds.height / 2 };
}

/** Clears transient state when assignment dragging ends. */
function stopWidgetDrag() {
  draggedWidget.source.classList.remove("dragging-widget");
  draggedWidget = null;
  clearWidgetDrop();
}

workspace.addEventListener("pointerdown", event => {
  const grip = event.target.closest("[data-widget-grip]");
  if (!grip || !event.isPrimary || event.button !== 0) return;
  draggedWidget = { source: grip.closest("[data-sort-widget]"), pointerId: event.pointerId };
  grip.setPointerCapture(event.pointerId);
});

workspace.addEventListener("pointermove", event => {
  if (event.pointerId !== draggedWidget?.pointerId) return;
  draggedWidget.source.classList.add("dragging-widget");
  clearWidgetDrop();
  const drop = widgetDropAt(event);
  if (drop) drop.target.dataset.widgetDrop = drop.after ? "after" : "before";
});

workspace.addEventListener("pointerup", event => {
  if (event.pointerId !== draggedWidget?.pointerId) return;
  const drop = widgetDropAt(event);
  if (drop) moveWidget(draggedWidget.source, drop.target, drop.after);
  stopWidgetDrag();
});

workspace.addEventListener("lostpointercapture", event => {
  if (event.pointerId === draggedWidget?.pointerId) stopWidgetDrag();
});

workspace.addEventListener("keydown", event => {
  if (event.key === "Enter" && event.target.matches('input[type="number"],input[type="text"]')) event.target.blur();
  if (!event.target.matches("[data-widget-grip]") || !["ArrowUp", "ArrowDown"].includes(event.key)) return;
  event.preventDefault();
  const source = event.target.closest("[data-sort-widget]");
  const after = event.key === "ArrowDown";
  moveWidget(source, after ? source.nextElementSibling : source.previousElementSibling, after);
});
bridge?.addEventListener("message", event => {
  if (event.data.type === "widgetChoices") {
    dashboardDialogs.showChoiceResult(event.data);
    return;
  }
  if (event.data.type === "widgetConfiguration") {
    dashboardDialogs.showConfigurationResult(event.data);
    return;
  }
  if (event.data.selectedId !== state?.selectedId) reorderingWidgets = false;
  state = event.data;
  for (const bar of state.bars) bar.widgetScales = Object.assign(Object.create(null), bar.widgetScales);
  render();
});
send("ready");
