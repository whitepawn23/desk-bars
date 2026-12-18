"use strict";

/** Keeps the new sidebar order while reusing entries whose presentation has not changed. */
function reconcileBarLinks(container, markup) {
  const template = document.createElement("template");
  template.innerHTML = markup;
  const byId = new Map(Array.from(container.children, row => [row.dataset.id, row]));
  const entries = Array.from(template.content.children, next => {
    const existing = byId.get(next.dataset.id);
    return existing?.isEqualNode(next) ? existing : next;
  });
  const keep = new Set(entries);
  for (const row of Array.from(container.children)) {
    if (!keep.has(row)) row.remove();
  }
  entries.forEach((row, index) => {
    if (container.children[index] !== row) container.insertBefore(row, container.children[index] ?? null);
  });
}

/** Records stable list items before an updated dashboard state replaces their markup. */
function captureDashboardList(container, keyAttribute) {
  if (matchMedia("(prefers-reduced-motion: reduce)").matches) return null;
  return new Map([...container.querySelectorAll("[" + keyAttribute + "]")].map(row =>
    [row.getAttribute(keyAttribute), { row, bounds: row.getBoundingClientRect() }]));
}

/** Fades added or removed list rows and moves the remaining rows into their new positions. */
function animateDashboardList(previous, container, keyAttribute) {
  if (!previous) return;
  const rows = [...container.querySelectorAll("[" + keyAttribute + "]")];
  const ids = rows.map(row => row.getAttribute(keyAttribute));
  if (previous.size === ids.length && [...previous.keys()].every((id, index) => id === ids[index])) return;

  const remaining = new Set(ids);
  for (const [id, entry] of previous)
    if (!remaining.has(id)) fadeDashboardRow(entry.row, entry.bounds);

  rows.forEach((row, index) => {
    const prior = previous.get(ids[index]);
    if (!prior) {
      row.animate([{ opacity: 0, translate: "0 5px" }, { opacity: 1, translate: "0 0" }],
        { duration: 220, easing: "cubic-bezier(.22,.75,.25,1)" });
      return;
    }
    row.getAnimations().forEach(animation => animation.cancel());
    const offset = prior.bounds.top - row.getBoundingClientRect().top;
    if (Math.abs(offset) < 1) return;
    const overshoot = -Math.sign(offset) * Math.min(2, Math.abs(offset) * 0.05);
    row.animate([
      { translate: "0 " + offset + "px", easing: "cubic-bezier(.22,.75,.25,1)" },
      { translate: "0 " + overshoot + "px", offset: .7, easing: "ease-out" },
      { translate: "0 0" }
    ], { duration: 275 });
  });
}

/** Keeps a noninteractive copy of a removed row visible during its short exit. */
function fadeDashboardRow(row, bounds) {
  if (!bounds.width || !bounds.height || bounds.bottom < 0 || bounds.top > innerHeight) return;
  const ghost = row.cloneNode(true);
  ghost.removeAttribute("data-id");
  ghost.classList.add("bar-link-exit");
  ghost.setAttribute("aria-hidden", "true");
  ghost.inert = true;
  for (const element of ghost.querySelectorAll("[id]")) element.removeAttribute("id");
  Object.assign(ghost.style, {
    top: bounds.top + "px", left: bounds.left + "px", width: bounds.width + "px", height: bounds.height + "px"
  });
  document.body.append(ghost);
  const animation = ghost.animate([{ opacity: 1 }, { opacity: 0 }], { duration: 215, easing: "ease-out" });
  animation.onfinish = animation.oncancel = () => ghost.remove();
}

/** Moves a single background between the hovered and selected sidebar rows. */
function createBarListHighlight(list, rows, highlight) {
  const surface = highlight.firstElementChild;
  const motion = matchMedia("(prefers-reduced-motion: reduce)");
  const timing = "cubic-bezier(0.22, 0.75, 0.25, 1)";
  let pointer;
  let selectedId;
  let target;
  let slide;
  let resize;
  let stretch;
  const observer = new ResizeObserver(() => place());
  const observed = new Set();

  /** Resolves the real row under a stationary cursor after list or scroll changes. */
  function hoveredRow() {
    if (!pointer) return null;
    const hit = document.elementFromPoint(pointer.x, pointer.y)?.closest(".bar-link[data-id]");
    return hit && rows.contains(hit) ? hit : null;
  }

  /** Retargets each animation from the layer's current on-screen geometry. */
  function place(force = false) {
    const selected = selectedId == null ? null : rows.querySelector('[data-id="' + CSS.escape(String(selectedId)) + '"]');
    const row = hoveredRow() ?? selected;
    if (!row) {
      slide?.cancel();
      resize?.cancel();
      stretch?.cancel();
      highlight.hidden = true;
      target = undefined;
      return;
    }

    // Measure the destination independently of a row's separate enter or reorder translation.
    const bounds = row.getBoundingClientRect();
    const origin = rows.getBoundingClientRect();
    const rowStyle = getComputedStyle(row);
    const [translatedX, translatedY] = rowStyle.translate.split(" ").map(Number.parseFloat);
    const x = bounds.left - origin.left - (translatedX || 0);
    const y = bounds.top - origin.top - (translatedY || 0);
    const { width, height } = bounds;
    const id = row.dataset.id;
    const radius = rowStyle.borderRadius;
    const moved = target && (Math.abs(target.x - x) > .1 || Math.abs(target.y - y) > .1);
    const resized = target && (Math.abs(target.width - width) > .1 || Math.abs(target.height - height) > .1);
    const switched = target && target.id !== id;
    if (!force && target && !moved && !resized && !switched && target.radius === radius) return;

    const animate = !force && !highlight.hidden && !motion.matches;
    const current = getComputedStyle(highlight);
    const oldTransform = current.transform;
    const oldWidth = current.width;
    const oldHeight = current.height;
    const transform = "translate(" + x + "px, " + y + "px)";
    const size = { width: width + "px", height: height + "px" };
    Object.assign(highlight.style, { transform, ...size, borderRadius: radius });
    highlight.hidden = false;

    if (!animate) {
      slide?.cancel();
      resize?.cancel();
      stretch?.cancel();
    } else {
      if (moved) {
        slide?.cancel();
        slide = highlight.animate([{ transform: oldTransform }, { transform }], { duration: 420, easing: timing });
      }
      if (resized) {
        resize?.cancel();
        resize = highlight.animate([{ width: oldWidth, height: oldHeight }, size], { duration: 240, easing: timing });
      }
      if (switched && moved) {
        const currentStretch = getComputedStyle(surface).transform;
        stretch?.cancel();
        stretch = surface.animate([
          { transform: currentStretch },
          { transform: "scaleY(1.14)", offset: .3, easing: "ease-out" },
          { transform: "scaleY(1)" }
        ], { duration: 420 });
      }
    }
    target = { id, x, y, width, height, radius };
  }

  /** Checks actual row dimensions after selection, insertion, removal, or content changes. */
  function update(id) {
    selectedId = id;
    const next = new Set([rows, ...rows.children]);
    for (const node of observed) {
      if (next.has(node)) continue;
      observer.unobserve(node);
      observed.delete(node);
    }
    for (const node of next) {
      if (observed.has(node)) continue;
      observer.observe(node);
      observed.add(node);
    }
    place();
  }

  list.addEventListener("pointermove", event => {
    if (event.pointerType === "touch") return;
    pointer = { x: event.clientX, y: event.clientY };
    place();
  });
  list.addEventListener("pointerleave", () => { pointer = undefined; place(); });
  list.addEventListener("scroll", () => place(), { passive: true });
  motion.addEventListener("change", () => {
    if (motion.matches)
      for (const row of rows.children) row.getAnimations().forEach(animation => animation.cancel());
    place(true);
  });
  return { update };
}
