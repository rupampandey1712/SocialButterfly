import { useRef, useState } from "react";
import { InsertEmoticonOutlined } from "@mui/icons-material";
import AnimatedModal from "../modal/AnimatedModal";
import { isComposingKey, moveFocusWithKey } from "../../utils/keyboard";
import "./emoji.css";

const groups = {
  Smileys: ["😀 grinning happy", "😃 smile happy", "😁 beaming", "😂 tears joy laugh", "🤣 rolling laughing", "😊 blush smile", "🥰 love hearts", "😍 heart eyes", "😘 kiss", "😎 cool sunglasses", "🥳 party celebration", "🥹 touched tears", "🥲 smiling tear", "😢 cry sad", "😭 sob crying", "😡 angry", "🤔 thinking", "🫠 melting", "😴 sleep", "🤗 hug", "🤩 star eyes", "😅 sweat smile", "🙃 upside down", "😉 wink"],
  Gestures: ["👋 wave hello", "👍 thumbs up like", "👎 thumbs down", "👏 clap", "🙌 raised hands", "🙏 thanks please", "🤝 handshake", "💪 strong muscle", "✌️ peace victory", "🤞 crossed fingers", "🫶 heart hands", "👌 okay"],
  Hearts: ["❤️ red heart love", "🧡 orange heart", "💛 yellow heart", "💚 green heart", "💙 blue heart", "💜 purple heart", "🖤 black heart", "🤍 white heart", "💕 two hearts", "💔 broken heart", "💯 hundred", "✨ sparkles", "🔥 fire", "🎉 party popper", "🎊 confetti", "✅ check", "🌈 rainbow", "⭐ star"],
  Life: ["🦋 butterfly", "🐶 dog", "🐱 cat", "🌸 flower", "🌻 sunflower", "🌍 earth", "☀️ sun", "🌙 moon", "☕ coffee", "🍕 pizza", "🎂 birthday cake", "🍰 cake", "🎁 gift", "🎵 music", "🎮 game", "⚽ football", "🏆 trophy", "📷 camera", "🚀 rocket", "💻 laptop"],
};

export function insertEmoji(value, emoji, start, end, maxLength) {
  const next = value.slice(0, start) + emoji + value.slice(end);
  return next.length <= maxLength ? next : value;
}

export default function EmojiPicker({ value, onChange, inputRef, maxLength = 2200, disabled = false }) {
  const [open, setOpen] = useState(false);
  const [query, setQuery] = useState("");
  const [category, setCategory] = useState("Smileys");
  const [selection, setSelection] = useState([value.length, value.length]);
  const gridRef = useRef(null);
  const entries = query.trim() ? Object.values(groups).flat().filter((entry) => entry.toLowerCase().includes(query.toLowerCase().trim())) : groups[category];

  const choose = (emoji, close) => {
    const next = insertEmoji(value, emoji, ...selection, maxLength);
    onChange(next);
    close();
    // Restore the composer and caret after the modal's exit animation.
    setTimeout(() => {
      inputRef.current?.focus();
      const caret = next === value ? selection[0] : selection[0] + emoji.length;
      inputRef.current?.setSelectionRange(caret, caret);
    }, 200);
  };

  return <>
    <button type="button" className="igIconButton emojiTrigger" aria-label="Add emoji" disabled={disabled} onClick={() => {
      setSelection([inputRef.current?.selectionStart ?? value.length, inputRef.current?.selectionEnd ?? value.length]);
      setQuery(""); setOpen(true);
    }}><InsertEmoticonOutlined /></button>
    {open && <AnimatedModal onClose={() => setOpen(false)} label="Choose emoji" className="emojiPicker">
      {(close) => <>
        <h2>Choose emoji</h2>
        <input autoFocus type="search" aria-label="Search emoji" placeholder="Search emoji" value={query} onChange={(event) => setQuery(event.target.value)} onKeyDown={(event) => {
          if (event.key === "ArrowDown" && !isComposingKey(event) && !event.ctrlKey && !event.metaKey && !event.altKey && !event.shiftKey && entries.length) {
            event.preventDefault(); gridRef.current?.querySelector("button")?.focus();
          }
        }} />
        <div className="emojiCategories" aria-label="Emoji categories">{Object.keys(groups).map((name) => <button type="button" key={name} aria-pressed={category === name} onClick={() => { setCategory(name); setQuery(""); }}>{name}</button>)}</div>
        <div className="emojiGrid" ref={gridRef} onKeyDown={(event) => moveFocusWithKey(event, "button", 6)}>{entries.map((entry) => {
          const [emoji, ...words] = entry.split(" ");
          return <button type="button" key={entry} aria-label={words.join(" ")} title={words.join(" ")} onClick={() => choose(emoji, close)}>{emoji}</button>;
        })}</div>
        {!entries.length && <p role="status">No emoji found. Try “heart” or “happy”.</p>}
      </>}
    </AnimatedModal>}
  </>;
}
