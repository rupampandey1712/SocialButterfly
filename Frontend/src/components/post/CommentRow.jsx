import { useState } from "react";
import { Link } from "react-router-dom";
import AttachmentMedia from "../attachments/AttachmentMedia";
import CommentGif from "./CommentGif";
import { ReportDialog } from "../safety/SafetyDialogs";
import { getPublicImageUrl, DEFAULT_AVATAR } from "../../utils/image";
import { getCurrentUser } from "../../utils/session";
import { timeAgo } from "../../utils/time";

/** One comment. Pass `id` to let other members report it (captions reuse this row without an id). */
export default function CommentRow({ id, user, text, createdAt, attachment, gifId, className = "", style }) {
  const [reporting, setReporting] = useState(false);
  const canReport = id != null && user && user.id !== getCurrentUser().id;
  return <div className={`commentRow ${className}`} style={style}>
    <Link to={user ? `/profile/${user.id}` : "#"}><img className="igAvatar" width={32} height={32} src={getPublicImageUrl(user?.imagePath)} alt="" onError={(event) => { event.currentTarget.src = DEFAULT_AVATAR; }} /></Link>
    <div className="commentBody">
      <p><Link to={user ? `/profile/${user.id}` : "#"} className="postCaptionName">{user?.name || "User"}</Link>{" "}{text}</p>
      <AttachmentMedia attachment={attachment} />
      <CommentGif gifId={gifId} />
      <div className="commentMeta">
        <time dateTime={createdAt}>{timeAgo(createdAt)}</time>
        {canReport && <button type="button" className="commentReport" onClick={() => setReporting(true)} aria-label={`Report comment by ${user.name || "this member"}`}>Report</button>}
      </div>
    </div>
    {reporting && <ReportDialog targetType="Comment" targetId={id} subject={user?.name} onClose={() => setReporting(false)} />}
  </div>;
}
