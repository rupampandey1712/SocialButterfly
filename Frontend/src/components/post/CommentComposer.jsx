import { useRef, useState } from "react";
import { CloseRounded } from "@mui/icons-material";
import EmojiPicker from "../emoji/EmojiPicker";
import AttachmentPicker, { AttachmentPreview } from "../attachments/AttachmentPicker";
import useAttachment from "../attachments/useAttachment";
import { addComment } from "../../utils/posts";
import { getCurrentUser } from "../../utils/session";
import { apiError } from "../../utils/account";
import "./commentComposer.css";

export default function CommentComposer({ postId, onPosted, inputRef, className = "" }) {
  const ownRef = useRef(null);
  const fieldRef = inputRef || ownRef;
  const attachment = useAttachment();
  const [text, setText] = useState("");
  const [gif, setGif] = useState(null);
  const [posting, setPosting] = useState(false);
  const [error, setError] = useState("");
  const canPost = Boolean(text.trim() || attachment.file || gif);

  const submit = async (event) => {
    event.preventDefault();
    // Nested picker portals must never submit the surrounding comment form.
    if (event.target !== event.currentTarget || !canPost || posting || !getCurrentUser().id) return;
    setPosting(true); setError("");
    try {
      const media = await attachment.upload();
      const created = await addComment(postId, getCurrentUser().id, text.trim(), media?.id, gif?.id);
      attachment.clear(); setGif(null); setText("");
      onPosted(created);
    } catch (error) { setError(apiError(error, "Couldn't post your comment. Please try again.")); }
    finally { setPosting(false); }
  };

  return <form className={`postAddComment commentComposer ${className}`} onSubmit={submit}>
    <AttachmentPreview value={attachment} disabled={posting} />
    {gif && <div className="commentGifPreview">
      <img src={gif.previewUrl} alt={gif.title} />
      <button type="button" className="igIconButton" aria-label="Remove GIF" disabled={posting} onClick={() => setGif(null)}><CloseRounded fontSize="small" /></button>
      <small>{gif.title}</small>
    </div>}
    <div className="commentComposerRow">
      <EmojiPicker value={text} onChange={setText} inputRef={fieldRef} maxLength={500} disabled={posting} />
      <input ref={fieldRef} value={text} onChange={(event) => setText(event.target.value)} aria-label="Add a comment" placeholder="Add a comment…" maxLength={500} disabled={posting} />
      <AttachmentPicker value={{ ...attachment, select: (file) => { if (file) { setGif(null); attachment.select(file); } } }} disabled={posting} showPreview={false} onSelectGif={(selected) => { attachment.remove(); setGif(selected); setError(""); }} />
      <button type="submit" className="igLinkButton" disabled={!canPost || posting}>{posting ? "Posting…" : "Post"}</button>
    </div>
    {error && <p className="commentComposerError" role="alert">{error}</p>}
  </form>;
}
