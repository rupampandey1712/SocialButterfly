import "../attachments/gifPicker.css";
import { ExternalMediaNotice } from "../privacy/PrivacyControls";

export default function CommentGif({ gifId }) {
  if (!gifId || !/^[A-Za-z0-9]{1,64}$/.test(gifId)) return null;
  return <div className="commentGif">
    <ExternalMediaNotice label="a GIPHY GIF"><iframe src={`https://giphy.com/embed/${gifId}`} title="GIF comment" loading="lazy" referrerPolicy="no-referrer" allowFullScreen /></ExternalMediaNotice>
    <a className="gifAttribution" href={`https://giphy.com/gifs/${gifId}`} target="_blank" rel="noopener noreferrer">View on <b>GIPHY</b></a>
  </div>;
}
