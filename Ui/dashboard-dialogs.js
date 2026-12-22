"use strict";

/** Coordinates dashboard dialogs and their form submissions. */
function createDashboardDialogs(send, onRemove) {
  const dialog = document.querySelector("#new-widget");
  const configureDialog = document.querySelector("#configure-widget");
  const removeBarDialog = document.querySelector("#remove-bar");
  let configRequestId = 0;
  let pendingConfigRequest;
  let targetInstance;
  const choiceRequests = new Map();
  const inlineRequests = new Map();

  /** Builds and opens the selected widget's configuration form. */
  function configureWidget(widget, barId, instance) {
    const fields = widget?.settings?.filter(field => Boolean(field.perInstance) === (barId !== undefined));
    if (!fields?.length) return;
    targetInstance = { barId, instanceId: instance?.id };
    configureDialog.dataset.widget = widget.id;
    configureDialog.querySelector("h2").textContent = widget.name;
    configureDialog.querySelector(".widget-config-fields").innerHTML = fields.map((field, index) =>
      configurationControls.render({ ...field, value: instance?.settings?.[field.key] ?? field.value }, index)).join("");
    configureDialog.showModal();
    configureDialog.querySelector('[data-config-key]')?.focus();
    for (const trigger of configureDialog.querySelectorAll("[data-choice-lookup]")) {
      if (trigger.closest(".config-picker").querySelector('input[type="hidden"]').value)
        configurationControls.requestChoices(trigger);
    }
  }

  document.addEventListener("loadwidgetchoices", event => {
    const trigger = event.target;
    const assignment = trigger.closest("[data-inline-widget]");
    const widgetId = assignment?.dataset.inlineWidget ?? configureDialog.dataset.widget;
    const { dependency } = event.detail;
    if (choiceRequests.get(trigger)?.dependency === dependency) return;
    const requestId = ++configRequestId;
    choiceRequests.set(trigger, { requestId, dependency });
    send("loadWidgetChoices", {
      requestId, widgetId, key: trigger.dataset.configKey, dependency,
      barId: assignment ? Number(assignment.dataset.barId) : undefined,
      instanceId: assignment?.dataset.instance || undefined
    });
  });

  /** Ignores options for closed forms, replaced fields, or a previously selected parent. */
  function showChoiceResult({ requestId, options = [], error }) {
    const trigger = [...choiceRequests.keys()].find(field => choiceRequests.get(field).requestId === requestId);
    if (!trigger) return;
    const pending = choiceRequests.get(trigger);
    choiceRequests.delete(trigger);
    if (!trigger.isConnected || (configureDialog.contains(trigger) && !configureDialog.open)) return;
    const dependency = configurationControls.choiceDependency(trigger);
    if (pending.dependency !== dependency) return;
    configurationControls.setChoices(trigger, dependency, options, error);
  }

  /** Applies validation errors to the matching request or closes the saved form. */
  function showConfigurationResult(message) {
    const inline = inlineRequests.get(message.requestId);
    if (inline) {
      inlineRequests.delete(message.requestId);
      inline(message.errors);
      return;
    }
    if (message.requestId !== pendingConfigRequest || !configureDialog.open) return;
    pendingConfigRequest = undefined;
    configureDialog.querySelector('button[type="submit"]').disabled = false;
    if (Object.keys(message.errors).length === 0) {
      configureDialog.close();
      return;
    }
    showFieldErrors(configureDialog, message.errors);
  }

  /** Displays host validation results beside the relevant controls. */
  function showFieldErrors(scope, errors) {
    let firstInvalid;
    for (const error of scope.querySelectorAll("[data-config-error]")) {
      const key = error.dataset.configError;
      const text = Object.hasOwn(errors, key) ? errors[key] : "";
      error.textContent = text;
      if (!key) continue;
      const field = scope.querySelector('[data-config-key="' + CSS.escape(key) + '"]');
      if (text) {
        field.setAttribute("aria-invalid", "true");
        firstInvalid ??= field;
      } else field.removeAttribute("aria-invalid");
    }
    firstInvalid?.focus();
  }

  /** Opens the confirmation for this specific bar, even if the selected bar later changes. */
  function requestRemoveBar(bar) {
    if (!bar) return;
    removeBarDialog.dataset.barId = bar.id;
    removeBarDialog.querySelector("#remove-bar-name").textContent = bar.name;
    removeBarDialog.showModal();
  }

  /** Removes only the bar identified in the open confirmation. */
  function confirmRemoveBar() {
    if (!removeBarDialog.open) return;
    const barId = Number(removeBarDialog.dataset.barId);
    removeBarDialog.close();
    onRemove(barId);
  }

  document.querySelector("#widget-form").addEventListener("submit", event => {
    event.preventDefault();
    const field = document.querySelector("#widget-name");
    const category = document.querySelector("#widget-category");
    const name = field.value.trim();
    if (!name) return;
    send("newWidget", { name, category: category.value.trim() });
    event.target.reset();
    dialog.close();
  });
  document.querySelector("#configure-widget-form").addEventListener("submit", event => {
    event.preventDefault();
    if (pendingConfigRequest !== undefined) return;
    const value = Object.fromEntries(new FormData(event.target));
    for (const field of event.target.querySelectorAll('input[type="checkbox"]')) value[field.name] = String(field.checked);
    pendingConfigRequest = ++configRequestId;
    event.submitter?.setAttribute("disabled", "");
    const label = targetInstance?.barId === undefined ? undefined : Array.from(
      configureDialog.querySelectorAll("[data-choice-lookup] .config-picker-value"), item => item.textContent).join(" · ");
    send("configureWidget", { ...targetInstance, widgetId: configureDialog.dataset.widget,
      requestId: pendingConfigRequest, value, label });
  });

  configureDialog.addEventListener("close", () => {
    pendingConfigRequest = undefined;
    for (const field of choiceRequests.keys()) if (configureDialog.contains(field)) choiceRequests.delete(field);
    configureDialog.querySelector('button[type="submit"]').disabled = false;
    configureDialog.querySelector('[data-config-error=""]').textContent = "";
  });

  return {
    startWidget() {
      dialog.showModal();
      dialog.querySelector("#widget-name").focus();
    },
    cancelWidget: () => dialog.close(),
    configureWidget,
    cancelConfig: () => configureDialog.close(),
    requestRemoveBar,
    cancelRemoveBar: () => removeBarDialog.close(),
    confirmRemoveBar,
    showConfigurationResult,
    showChoiceResult,
    showFieldErrors,
    saveInline(payload, callback) {
      const requestId = ++configRequestId;
      inlineRequests.set(requestId, callback);
      send("configureWidget", { ...payload, requestId });
    }
  };
}
