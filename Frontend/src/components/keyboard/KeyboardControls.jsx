import { useEffect, useState } from "react";
import { useNavigate } from "react-router-dom";
import AnimatedModal from "../modal/AnimatedModal";
import { isComposingKey } from "../../utils/keyboard";
import "./keyboard.css";

export function isTypingTarget(target) {
  return Boolean(target?.closest?.('input, textarea, select, [contenteditable]:not([contenteditable="false"]), [role="textbox"]'));
}

export default function KeyboardControls({ onCreate, onSearch }) {
  const navigate = useNavigate();
  const [help, setHelp] = useState(false);
  useEffect(() => {
    const handleKey = (event) => {
      if (event.defaultPrevented || isComposingKey(event) || event.repeat || document.querySelector('[role="dialog"]')) return;
      const key = (event.key || "").toLowerCase();
      if (key === "k" && (event.ctrlKey || event.metaKey) && !event.altKey && !event.shiftKey) {
        event.preventDefault(); onSearch(); return;
      }
      if (event.ctrlKey || event.metaKey || event.altKey || isTypingTarget(event.target)) return;
      const cards = [...document.querySelectorAll(".postCard")];
      if ((key === "j" || key === "k") && cards.length) {
        event.preventDefault();
        const current = cards.findIndex((card) => card.contains(document.activeElement));
        const visible = cards.findIndex((card) => { const bounds = card.getBoundingClientRect(); return bounds.bottom > 100 && bounds.top < window.innerHeight; });
        const index = current < 0 ? Math.max(0, visible) : Math.max(0, Math.min(cards.length - 1, current + (key === "j" ? 1 : -1)));
        cards[index].focus({ preventScroll: true });
        cards[index].scrollIntoView?.({ behavior: "smooth", block: "center" });
        return;
      }
      const card = document.activeElement?.closest?.(".postCard") || cards.find((candidate) => {
        const bounds = candidate.getBoundingClientRect();
        return bounds.bottom > 100 && bounds.top < window.innerHeight;
      });
      const postAction = { l: '[aria-label="Like"], [aria-label="Unlike"]', c: '[aria-label="Comment"]', s: '[aria-label="Share"]' }[key];
      if (card && postAction) { event.preventDefault(); card.focus({ preventScroll: true }); card.querySelector(postAction)?.click(); return; }
      const actions = { h: () => navigate("/"), m: () => navigate("/chat"), e: () => navigate("/explore"), p: () => navigate("/profile"), n: onCreate, "/": onSearch, "?": () => setHelp(true) };
      if (actions[key]) { event.preventDefault(); actions[key](); }
    };
    document.addEventListener("keydown", handleKey);
    return () => document.removeEventListener("keydown", handleKey);
  }, [navigate, onCreate, onSearch]);
  return <>
    <button type="button" className="keyboardHelpButton" onClick={() => setHelp(true)} aria-label="Keyboard shortcuts" aria-keyshortcuts="Shift+/" title="Keyboard shortcuts (?)">?</button>
    {help && <AnimatedModal onClose={() => setHelp(false)} className="keyboardHelp" label="Keyboard shortcuts">
      <h2>Keyboard shortcuts</h2>
      <p>Navigation shortcuts work when you aren’t typing.</p>
      <dl>{[["H", "Home"], ["E", "Explore"], ["M", "Messages"], ["P", "Profile"], ["N", "Create a post"], ["/ or Ctrl / ⌘ + K", "Search people"], ["J / K", "Next / previous feed post"], ["L / C / S", "Like / comment / share focused or visible post"], ["↑ / ↓", "Move through chat contacts"], ["Arrow keys", "Move through emoji choices"], ["Home / End", "First / last contact or emoji"], ["?", "Show shortcuts"], ["Tab / Shift + Tab", "Move between controls"], ["Enter / Space", "Activate a focused button"], ["Escape", "Close the current dialog"], ["Enter", "Send a message or comment"], ["Shift + Enter", "New line in a message"], ["Ctrl / ⌘ + Enter", "Publish a caption or send a post share"]].map(([key, action]) => <div key={`${key}${action}`}><dt><kbd>{key}</kbd></dt><dd>{action}</dd></div>)}</dl>
    </AnimatedModal>}
  </>;
}
