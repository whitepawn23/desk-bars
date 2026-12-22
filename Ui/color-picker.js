"use strict";

/** Hosts one color picker shared by clock labels and bar appearance. */
function createColorPicker(escape) {
  const dialog = document.querySelector("#color-picker");
  const heading = dialog.querySelector("h2");
  const plane = dialog.querySelector("[data-color-plane]");
  const hueSlider = dialog.querySelector(".color-picker-hue");
  const hexInput = dialog.querySelector("#color-picker-hex");
  const preview = dialog.querySelector(".color-picker-preview");
  const swatches = dialog.querySelector(".color-picker-swatches");
  const apply = dialog.querySelector('[type="submit"]');
  const error = dialog.querySelector("#color-picker-error");
  const presets = ["#1C222D", "#4C5D74", "#E5EBF3", "#3E6CA6", "#5754A2", "#8F6FBA", "#974765", "#B87935"];
  let draft;
  let onApply;
  let pointerId;

  swatches.innerHTML = presets.map(hex =>
    '<button type="button" class="swatch" data-color-preset="' + hex + '" style="--swatch:' + hex +
    '" aria-label="' + hex + '" data-tooltip="' + hex + '" aria-pressed="false"></button>').join("");

  /** Accepts three or six hexadecimal digits and returns a canonical six-digit color. */
  function normalizeHex(value) {
    const text = (value ?? "").trim();
    if (!/^#?(?:[0-9a-f]{3}|[0-9a-f]{6})$/i.test(text)) return null;
    const digits = text.replace(/^#/, "").toUpperCase();
    return "#" + (digits.length === 3 ? [...digits].map(digit => digit + digit).join("") : digits);
  }

  /** Converts a canonical RGB color to hue, saturation, and brightness. */
  function toHsv(hex, fallbackHue = 0) {
    const [red, green, blue] = hex.slice(1).match(/../g).map(channel => parseInt(channel, 16) / 255);
    const high = Math.max(red, green, blue);
    const spread = high - Math.min(red, green, blue);
    let hue = fallbackHue;
    if (spread) {
      const sector = high === red ? (green - blue) / spread :
        high === green ? 2 + (blue - red) / spread : 4 + (red - green) / spread;
      hue = (sector * 60 + 360) % 360;
    }
    return { hue, saturation: high ? spread / high : 0, brightness: high };
  }

  /** Converts the current hue, saturation, and brightness to hexadecimal RGB. */
  function toHex({ hue, saturation, brightness }) {
    return "#" + [5, 3, 1].map(offset => {
      const sector = (offset + hue / 60) % 6;
      const channel = brightness * (1 - saturation * Math.max(0, Math.min(1, sector, 4 - sector)));
      return Math.round(channel * 255).toString(16).padStart(2, "0");
    }).join("").toUpperCase();
  }

  /** Draws the current draft color without committing it to the bar. */
  function paint(hex) {
    plane.style.setProperty("--hue", String(draft.hue));
    plane.style.setProperty("--saturation", draft.saturation * 100 + "%");
    plane.style.setProperty("--brightness-position", (1 - draft.brightness) * 100 + "%");
    hueSlider.value = Math.min(359, Math.round(draft.hue));
    preview.style.backgroundColor = hex;
    for (const swatch of swatches.children)
      swatch.setAttribute("aria-pressed", String(swatch.dataset.colorPreset === hex));
  }

  /** Updates the preview and whether the current text is safe to apply. */
  function validate(hex) {
    const invalid = !hex;
    apply.disabled = invalid;
    hexInput.setAttribute("aria-invalid", String(invalid));
    error.textContent = invalid ? "Ingresa 3 o 6 dígitos hexadecimales." : "";
  }

  /** Updates the hex field when the user selects a color graphically. */
  function updateDraft() {
    const hex = toHex(draft);
    hexInput.value = hex;
    paint(hex);
    validate(hex);
  }

  /** Shows an isolated draft of the currently saved color. */
  function open({ title, value, commit }) {
    heading.textContent = title;
    onApply = commit;
    const hex = normalizeHex(value) ?? presets[0];
    draft = toHsv(hex);
    updateDraft();
    dialog.showModal();
    hexInput.focus();
    hexInput.select();
  }

  /** Renders a color swatch button for another editor control. */
  function trigger(value, label, showHex = false) {
    const hex = normalizeHex(value) ?? presets[0];
    return '<button class="field color-picker-trigger' + (showHex ? " with-hex" : "") +
      '" type="button" data-color-open aria-haspopup="dialog" aria-controls="color-picker" aria-label="' + escape(label + (showHex ? " " + hex : "")) + '">' +
      '<span class="color-picker-sample" style="--selected-color:' + hex + '" aria-hidden="true"></span>' +
      (showHex ? "<span>" + hex + "</span>" : "") + "</button>";
  }

  /** Keeps a picker coordinate within the color field. */
  function clamp(value) {
    return Math.max(0, Math.min(1, value));
  }

  /** Chooses saturation and brightness from a pointer position. */
  function moveHandle(event) {
    const bounds = plane.getBoundingClientRect();
    draft.saturation = clamp((event.clientX - bounds.left) / bounds.width);
    draft.brightness = 1 - clamp((event.clientY - bounds.top) / bounds.height);
    updateDraft();
  }

  plane.addEventListener("pointerdown", event => {
    if (!event.isPrimary || event.button !== 0) return;
    pointerId = event.pointerId;
    plane.setPointerCapture(pointerId);
    moveHandle(event);
  });
  plane.addEventListener("pointermove", event => {
    if (event.pointerId === pointerId) moveHandle(event);
  });
  plane.addEventListener("lostpointercapture", () => { pointerId = undefined; });

  const directions = new Map([
    ["ArrowLeft", [-1, 0]], ["ArrowRight", [1, 0]], ["ArrowDown", [0, -1]], ["ArrowUp", [0, 1]]
  ]);
  plane.addEventListener("keydown", event => {
    const change = directions.get(event.key);
    if (!change) return;
    event.preventDefault();
    const step = event.shiftKey ? 0.1 : 0.01;
    draft.saturation = clamp(draft.saturation + change[0] * step);
    draft.brightness = clamp(draft.brightness + change[1] * step);
    updateDraft();
  });

  hueSlider.addEventListener("input", () => {
    draft.hue = Number(hueSlider.value);
    updateDraft();
  });
  swatches.addEventListener("click", event => {
    const preset = event.target.closest("[data-color-preset]");
    if (!preset) return;
    draft = toHsv(preset.dataset.colorPreset, draft.hue);
    updateDraft();
  });
  hexInput.addEventListener("input", () => {
    const hex = normalizeHex(hexInput.value);
    validate(hex);
    if (!hex) return;
    draft = toHsv(hex, draft.hue);
    paint(hex);
  });

  dialog.querySelector("form").addEventListener("submit", event => {
    event.preventDefault();
    const hex = normalizeHex(hexInput.value);
    if (!hex) return;
    const commit = onApply;
    dialog.close();
    commit?.(hex);
  });
  dialog.querySelector("[data-color-cancel]").addEventListener("click", () => dialog.close());
  dialog.addEventListener("close", () => { onApply = undefined; });
  return { open, trigger };
}
