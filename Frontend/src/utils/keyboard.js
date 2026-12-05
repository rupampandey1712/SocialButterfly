export function isComposingKey(event) {
  return event.isComposing || event.nativeEvent?.isComposing || event.keyCode === 229;
}

export function isSubmitKey(event) {
  return event.key === "Enter" && (event.ctrlKey || event.metaKey) &&
    !event.altKey && !event.shiftKey && !event.repeat && !isComposingKey(event);
}

// Use on a group of native controls. Enter and Space keep their native behavior.
export function moveFocusWithKey(event, selector, columns = 1) {
  if (event.defaultPrevented || event.ctrlKey || event.metaKey || event.altKey || event.shiftKey || isComposingKey(event)) return;
  const controls = [...event.currentTarget.querySelectorAll(selector)].filter((control) => !control.disabled && !control.hidden);
  const index = controls.indexOf(event.target);
  if (index < 0) return;
  const moves = { ArrowDown: index + columns, ArrowUp: index - columns, Home: 0, End: controls.length - 1 };
  if (columns > 1) { moves.ArrowRight = index + 1; moves.ArrowLeft = index - 1; }
  if (!(event.key in moves)) return;
  event.preventDefault();
  const next = controls[Math.max(0, Math.min(controls.length - 1, moves[event.key]))];
  next?.focus();
  next?.scrollIntoView?.({ block: "nearest" });
}
