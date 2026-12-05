import { useRef, useState } from "react";
import { AttachFileRounded, CloseRounded } from "@mui/icons-material";
import AttachmentMedia from "./AttachmentMedia";
import GifPicker from "./GifPicker";
import { attachmentAccept } from "./useAttachment";
import "./attachments.css";

export function AttachmentPreview({ value, disabled = false }) {
  if (!value.preview) return null;
  return <div className="attachmentPreview">
    <AttachmentMedia attachment={value.preview} />
    <button type="button" className="igIconButton attachmentRemove" aria-label="Remove attachment" disabled={disabled} onClick={value.remove}><CloseRounded fontSize="small" /></button>
    <small>{value.file?.name}</small>
    {value.progress !== null && <div className="attachmentUploadProgress" role="status">{value.progress >= 1 ? "Ready to send" : `Uploading ${Math.round(value.progress * 100)}%`}</div>}
  </div>;
}

export default function AttachmentPicker({ value, disabled = false, showPreview = true, onSelectGif }) {
  const input = useRef(null);
  const gifs = useRef(null);
  const [browsingGifs, setBrowsingGifs] = useState(false);
  return <div className="attachmentPicker">
    <div className="attachmentControls">
      <button type="button" className="igIconButton" disabled={disabled} onClick={() => input.current?.click()} aria-label="Attach image, video or audio" title="Attach image, video or audio"><AttachFileRounded /></button>
      <button type="button" className="igIconButton attachmentGifButton" disabled={disabled} onClick={() => onSelectGif ? setBrowsingGifs(true) : gifs.current?.click()} aria-label={onSelectGif ? "Search GIFs" : "Attach GIF"} title={onSelectGif ? "Search GIFs" : "Choose a GIF file"}>GIF</button>
      <input ref={input} type="file" accept={attachmentAccept} hidden onChange={(event) => { value.select(event.target.files?.[0]); event.target.value = ""; }} />
      <input ref={gifs} type="file" accept="image/gif,.gif" hidden onChange={(event) => { value.select(event.target.files?.[0]); event.target.value = ""; }} />
    </div>
    {showPreview && <AttachmentPreview value={value} disabled={disabled} />}
    {browsingGifs && <GifPicker onClose={() => setBrowsingGifs(false)} onSelect={onSelectGif} onUpload={() => gifs.current?.click()} />}
  </div>;
}
