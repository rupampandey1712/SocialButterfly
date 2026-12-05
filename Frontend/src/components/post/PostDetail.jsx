import { useEffect, useRef, useState } from "react";
import { Link } from "react-router-dom";
import { MoreHoriz } from "@mui/icons-material";
import PostMedia from "./PostMedia";
import PostActions from "./PostActions";
import CommentComposer from "./CommentComposer";
import CommentRow from "./CommentRow";
import PostOptions from "./PostOptions";
import { usePostLike } from "./usePostLike";
import { fetchComments } from "../../utils/posts";
import { getPublicImageUrl, DEFAULT_AVATAR } from "../../utils/image";
import { timeAgo } from "../../utils/time";
import "./post.css";

/** Post view: media on the left, header + comments + actions on the right. */
export default function PostDetail({ post, onUpdate, onDelete }) {
  const [comments, setComments] = useState(null);
  const [showOptions, setShowOptions] = useState(false);
  const inputRef = useRef(null);
  const listRef = useRef(null);
  const like = usePostLike(post, onUpdate);
  const author = post.user;

  useEffect(() => {
    let isActive = true;
    fetchComments(post.id)
      .then((data) => isActive && setComments(data))
      .catch(() => isActive && setComments([]));
    return () => { isActive = false; };
  }, [post.id]);

  return (
    <div className={`postDetail ${post.imagePath ? "" : "noMedia"}`}>
      {post.imagePath && (
        <div className="postDetailMedia">
          <PostMedia post={post} onDoubleTap={() => like({ onlyLike: true })} className="isContained" />
        </div>
      )}

      <div className="postDetailSide">
        <header className="postHeader postDetailHeader">
          <Link to={author ? `/profile/${author.id}` : "#"} className="postAuthor">
            <span className="igRing">
              <img
                className="igAvatar"
                width={32}
                height={32}
                src={getPublicImageUrl(author?.imagePath)}
                alt=""
                onError={(e) => { e.currentTarget.src = DEFAULT_AVATAR; }}
              />
            </span>
            <span className="postAuthorName">{author?.name || "User"}</span>
          </Link>
          <button type="button" className="igIconButton postMore" onClick={() => setShowOptions(true)} aria-label="More options">
            <MoreHoriz />
          </button>
        </header>

        <div className="postDetailComments" ref={listRef}>
          {post.description && (
            <CommentRow user={author} text={post.description} createdAt={post.createdAt} />
          )}
          {comments === null ? (
            [0, 1, 2].map((i) => (
              <div key={i} className="commentRow">
                <div className="skeleton" style={{ width: 32, height: 32, borderRadius: "50%" }} />
                <div className="commentBody">
                  <div className="skeleton" style={{ width: `${70 - i * 15}%`, height: 12, marginBottom: 6 }} />
                  <div className="skeleton" style={{ width: 40, height: 10 }} />
                </div>
              </div>
            ))
          ) : comments.length === 0 && !post.description ? (
            <div className="postDetailEmpty igFadeIn">
              <h3>No comments yet.</h3>
              <p>Start the conversation.</p>
            </div>
          ) : (
            comments.map((c, i) => (
              <CommentRow
                key={c.id}
                id={c.id}
                user={c.user}
                text={c.text}
                attachment={c.attachment}
                gifId={c.gifId}
                createdAt={c.createdAt}
                className={c.isNew ? "commentNew" : "igFadeUp"}
                style={c.isNew ? undefined : { animationDelay: `${Math.min(i, 8) * 40}ms` }}
              />
            ))
          )}
        </div>

        <div className="postDetailFooter">
          <PostActions post={post} onLike={() => like()} onComment={() => inputRef.current?.focus()} />
          <time className="postDetailTime" dateTime={post.createdAt}>{timeAgo(post.createdAt)}</time>
          <CommentComposer postId={post.id} inputRef={inputRef} className="postDetailForm" onPosted={(created) => {
            setComments((previous) => [...(previous || []), { ...created, isNew: true }]);
            onUpdate({ ...post, commentCount: post.commentCount + 1 });
            requestAnimationFrame(() => listRef.current?.scrollTo?.({ top: listRef.current.scrollHeight, behavior: "smooth" }));
          }} />
        </div>
      </div>

      {showOptions && (
        <PostOptions post={post} onClose={() => setShowOptions(false)} onDeleted={onDelete} />
      )}
    </div>
  );
}
