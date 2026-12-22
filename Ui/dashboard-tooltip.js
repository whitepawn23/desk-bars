"use strict";

(() => {
  const tooltip = document.querySelector("#dashboard-tooltip");
  let anchor;
  let timer;
  const observer = new ResizeObserver(() => {
    if (!anchor?.getClientRects().length) hide();
  });

  /** Positions the shared tooltip against its control and within the dashboard viewport. */
  function position() {
    const bounds = anchor.getBoundingClientRect();
    const x = Math.max(8, Math.min(bounds.left, innerWidth - tooltip.offsetWidth - 8));
    const above = bounds.top - tooltip.offsetHeight - 6;
    const y = above >= 8 ? above : Math.min(bounds.bottom + 6, innerHeight - tooltip.offsetHeight - 8);
    tooltip.style.left = x + "px";
    tooltip.style.top = Math.max(8, y) + "px";
  }

  /** Dismisses both a visible tooltip and any pending hover. */
  function hide() {
    clearTimeout(timer);
    observer.disconnect();
    if (tooltip.matches(":popover-open")) tooltip.hidePopover();
    if (anchor) {
      const ids = (anchor.getAttribute("aria-describedby") ?? "").split(/\s+/).filter(id => id && id !== tooltip.id);
      if (ids.length) anchor.setAttribute("aria-describedby", ids.join(" "));
      else anchor.removeAttribute("aria-describedby");
    }
    anchor = undefined;
  }

  /** Schedules the one shared tooltip for pointer and keyboard interaction. */
  function show(target) {
    if (!target?.dataset.tooltip || target === anchor) return;
    hide();
    anchor = target;
    timer = setTimeout(() => {
      if (!target.isConnected || !target.getClientRects().length) { hide(); return; }
      tooltip.replaceChildren();
      if (target.dataset.tooltipHeading) {
        const heading = document.createElement("strong");
        heading.textContent = target.dataset.tooltipHeading;
        tooltip.append(heading);
      }
      tooltip.append(target.dataset.tooltip);
      (target.closest("dialog") ?? document.body).append(tooltip);
      tooltip.showPopover();
      const describedBy = target.getAttribute("aria-describedby");
      target.setAttribute("aria-describedby", describedBy ? describedBy + " " + tooltip.id : tooltip.id);
      position();
      observer.observe(target);
    }, 350);
  }

  document.addEventListener("pointerover", event => {
    if (event.pointerType !== "touch") show(event.target.closest("[data-tooltip]"));
  });
  document.addEventListener("pointerout", event => {
    if (anchor?.contains(event.target) && !anchor.contains(event.relatedTarget)) hide();
  });
  document.addEventListener("focusin", event => {
    if (event.target.matches(":focus-visible")) show(event.target.closest("[data-tooltip]"));
  });
  document.addEventListener("focusout", event => {
    if (anchor?.contains(event.target) && !anchor.contains(event.relatedTarget)) hide();
  });
  document.addEventListener("pointerdown", hide);
  document.addEventListener("scroll", hide, true);
  window.addEventListener("resize", hide);
  document.addEventListener("keydown", event => {
    if (event.key !== "Escape" || !anchor) return;
    if (tooltip.matches(":popover-open")) event.preventDefault();
    hide();
  });
  document.addEventListener("close", event => {
    if (anchor && event.target.contains(anchor)) hide();
  }, true);
})();
