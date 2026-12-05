import { useCallback, useEffect, useRef, useState } from "react";
import { createPortal } from "react-dom";
import { CloseRounded } from "@mui/icons-material";
import "./animatedModal.css";

const exitDurationMs = 180;
const modalStack = [];
const focusableSelector = 'button:not(:disabled), a[href], input:not(:disabled), textarea:not(:disabled), select:not(:disabled), [tabindex="0"]';

/**
 * Portal modal with enter/exit animations. `onClose` fires after the exit
 * animation finishes, so callers can simply unmount on close.
 */
export default function AnimatedModal({ onClose, children, className = "", showClose = true, label, onKeyDown }) {
  const [isClosing, setIsClosing] = useState(false);
  const backdropRef = useRef(null);
  const previousFocusRef = useRef(document.activeElement);
  const closingRef = useRef(false);
  const closeRef = useRef(onClose);
  closeRef.current = onClose;
  const timerRef = useRef(null);

  const requestClose = useCallback(() => {
    if (closingRef.current) return;
    closingRef.current = true;
    setIsClosing(true);
    timerRef.current = setTimeout(() => closeRef.current(), exitDurationMs);
  }, []);

  useEffect(() => {
    const root = backdropRef.current;
    const previousFocus = previousFocusRef.current;
    modalStack.push(root);
    const focusTimer = setTimeout(() => {
      if (modalStack.at(-1) === root && !root.contains(document.activeElement)) (root.querySelector('[autofocus]') || root.querySelector(focusableSelector) || root.querySelector('[role="dialog"]'))?.focus();
    }, 0);
    const onKeyDown = (event) => {
      if (modalStack.at(-1) !== root || event.defaultPrevented) return;
      if (event.key === "Escape") { event.preventDefault(); requestClose(); }
      if (event.key === "Tab") {
        const nodes = [...root.querySelectorAll(focusableSelector)].filter((node) => !node.hidden && node.getAttribute("aria-hidden") !== "true");
        const first = nodes[0];
        const last = nodes.at(-1);
        if (!first) { event.preventDefault(); root.querySelector('[role="dialog"]')?.focus(); }
        else if (event.shiftKey && (document.activeElement === first || !root.contains(document.activeElement))) { event.preventDefault(); last.focus(); }
        else if (!event.shiftKey && (document.activeElement === last || !root.contains(document.activeElement))) { event.preventDefault(); first.focus(); }
      }
    };
    const previousOverflow = document.body.style.overflow;
    document.body.style.overflow = "hidden";
    document.addEventListener("keydown", onKeyDown);
    return () => {
      clearTimeout(focusTimer);
      clearTimeout(timerRef.current);
      modalStack.splice(modalStack.indexOf(root), 1);
      document.body.style.overflow = previousOverflow;
      document.removeEventListener("keydown", onKeyDown);
      if (previousFocus?.isConnected) previousFocus.focus();
    };
  }, [requestClose]);

  return createPortal(
    <div
      ref={backdropRef}
      className={`igModalBackdrop ${isClosing ? "isClosing" : ""}`}
      onMouseDown={(event) => {
        if (event.target === event.currentTarget) requestClose();
      }}
    >
      {showClose && (
        <button type="button" className="igModalClose" onClick={requestClose} aria-label="Close">
          <CloseRounded />
        </button>
      )}
      <div className={`igModalPanel ${className}`} role="dialog" aria-modal="true" aria-label={label} tabIndex={-1} onKeyDown={onKeyDown}>
        {typeof children === "function" ? children(requestClose) : children}
      </div>
    </div>,
    document.body
  );
}
