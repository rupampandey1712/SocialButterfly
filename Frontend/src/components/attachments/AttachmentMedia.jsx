import { useEffect, useState } from "react";
import { playback } from "../../utils/media";
import "./attachments.css";

export default function AttachmentMedia({ attachment }) {
  const [failed, setFailed] = useState(false);
  useEffect(() => setFailed(false), [attachment?.url]);
  if (!attachment) return null;
  const { url, type, name } = attachment;
  const error = () => setFailed(true);
  return <div className={`attachmentMedia is-${type}`}>
    {failed ? <p role="status">This attachment could not be loaded.</p> : type === "image" || type === "gif" ?
      <a href={url} target="_blank" rel="noopener noreferrer" aria-label={`Open ${name || type}`}><img src={url} alt={name || "Attached image"} loading="lazy" onError={error} /></a> :
      type === "video" ? <video src={url} aria-label={name || "Attached video"} controls playsInline preload="metadata" onPlay={(event) => playback.claim(event.currentTarget)} onError={error} /> :
      type === "audio" ? <><span className="attachmentName">{name || "Audio message"}</span><audio src={url} aria-label={name || "Attached audio"} controls preload="metadata" onPlay={(event) => playback.claim(event.currentTarget)} onError={error} /></> : null}
    {type === "gif" && <span className="attachmentGifBadge">GIF</span>}
  </div>;
}
