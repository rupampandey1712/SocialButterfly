import { useEffect, useRef, useState } from "react";
import axios from "axios";
import AnimatedModal from "../modal/AnimatedModal";
import EmojiPicker from "../emoji/EmojiPicker";
import { getCurrentUser } from "../../utils/session";
import { getApiUrl } from "../../utils/api";
import { DEFAULT_AVATAR, getPublicImageUrl } from "../../utils/image";
import { showToast } from "../toast/Toaster";
import { copyPostLink, getPostUrl } from "../../utils/sharing";
import ExternalPostShare from "./ExternalPostShare";
import { isSubmitKey } from "../../utils/keyboard";
import useAttachment from "../attachments/useAttachment";
import AttachmentPicker from "../attachments/AttachmentPicker";
import { apiError } from "../../utils/account";
import "./sharePost.css";

export default function SharePostModal({ post, onClose }) {
  const attachment = useAttachment();
  const [people, setPeople] = useState([]);
  const [selected, setSelected] = useState([]);
  const [query, setQuery] = useState("");
  const [note, setNote] = useState("");
  const [loading, setLoading] = useState(true);
  const [sending, setSending] = useState(false);
  const [error, setError] = useState("");
  const noteRef = useRef(null);
  const attempts = useRef(new Map());
  const userId = getCurrentUser().id;
  const url = getPostUrl(post.id);

  useEffect(() => {
    let active = true;
    Promise.allSettled([
      axios.get(getApiUrl(`/api/Friends/${userId}/friends`)),
      axios.get(getApiUrl(`/api/Follows/${userId}/following`)),
      axios.get(getApiUrl(`/api/Follows/${userId}/followers`)),
    ]).then((results) => {
      if (!active) return;
      const users = results.flatMap((result) => result.status === "fulfilled" && Array.isArray(result.value.data) ? result.value.data : []);
      setPeople([...new Map(users.filter((user) => Number(user.id) !== Number(userId)).map((user) => [user.id, user])).values()]);
      if (results.some((result) => result.status === "rejected")) setError("Some connections could not be loaded. You can still share the post link.");
      setLoading(false);
    });
    return () => { active = false; };
  }, [userId]);

  const send = async () => {
    if (sending || !selected.length) return;
    setSending(true); setError("");
    let media;
    try { media = await attachment.upload(); }
    catch (error) { setError(apiError(error, "Couldn't upload attachment. Try again.")); setSending(false); return; }
    const content = `${note.trim() ? `${note.trim()}\n\n` : ""}${url}`;
    const results = await Promise.allSettled(selected.map((receiverId) => {
      // Reuse IDs on retries so a lost response cannot queue duplicate messages.
      const key = `${receiverId}:${content}:${media?.id || ""}`;
      if (!attempts.current.has(key)) attempts.current.set(key, crypto.randomUUID());
      return axios.post(getApiUrl("/api/Chat"), { receiverId, content, clientMessageId: attempts.current.get(key), ...(media ? { attachmentId: media.id } : {}) });
    }));
    const failed = selected.filter((_, index) => results[index].status === "rejected");
    const count = selected.length - failed.length;
    if (count) showToast(`Post queued for ${count} ${count === 1 ? "person" : "people"}`);
    setSelected(failed); setSending(false);
    if (failed.length) setError("Couldn't send to everyone. Retry the remaining selected recipients.");
    else { attachment.clear(); onClose(); }
  };

  return <AnimatedModal onClose={onClose} label="Share post" className="sharePostModal" onKeyDown={(event) => {
    if (event.target.closest('[role="dialog"]') === event.currentTarget && isSubmitKey(event)) { event.preventDefault(); send(); }
  }}>
    <h2>Share post</h2>
    <ExternalPostShare post={post} note={note} disabled={sending} />
    <p>Send to friends and connections</p>
    <input autoFocus type="search" aria-label="Search connections" placeholder="Search connections" value={query} onChange={(event) => setQuery(event.target.value)} />
    <div className="sharePeople" aria-busy={loading}>
      {loading ? <p role="status">Loading connections…</p> : people.filter((person) => `${person.name || ""} ${person.username || ""}`.toLowerCase().includes(query.toLowerCase())).map((person) => <label className="sharePerson" key={person.id}>
        <img src={getPublicImageUrl(person.imagePath)} alt="" onError={(event) => { event.currentTarget.src = DEFAULT_AVATAR; }} />
        <span>{person.name || person.username || "Member"}</span>
        <input type="checkbox" checked={selected.includes(person.id)} disabled={sending} onChange={() => setSelected((previous) => previous.includes(person.id) ? previous.filter((id) => id !== person.id) : [...previous, person.id])} />
      </label>)}
      {!loading && !people.length && <p>No connections yet. Follow people or add friends to share directly.</p>}
      {!loading && people.length > 0 && !people.some((person) => `${person.name || ""} ${person.username || ""}`.toLowerCase().includes(query.toLowerCase())) && <p>No matching connections.</p>}
    </div>
    <div className="shareNote">
      <textarea ref={noteRef} aria-label="Add a message" placeholder="Add a message (optional)" maxLength={1000} value={note} disabled={sending} onChange={(event) => setNote(event.target.value)} />
      <EmojiPicker value={note} onChange={setNote} inputRef={noteRef} maxLength={1000} disabled={sending} />
    </div>
    <div className="shareAttachments"><AttachmentPicker value={attachment} disabled={sending} /></div>
    {error && <p role="alert">{error}</p>}
    <footer>
      <button type="button" className="igButton secondary" onClick={() => copyPostLink(post.id)}>Copy link</button>
      <button type="button" className="igButton" onClick={send} aria-keyshortcuts="Control+Enter Meta+Enter" title="Send (Ctrl/⌘ + Enter)" disabled={sending || !selected.length}>{sending ? "Sending…" : `Send${selected.length ? ` (${selected.length})` : ""}`}</button>
    </footer>
  </AnimatedModal>;
}
