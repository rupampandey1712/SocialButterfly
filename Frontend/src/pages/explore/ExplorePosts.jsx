import { useCallback, useEffect, useRef, useState } from "react";
import { Favorite, PlayArrowRounded, MusicNoteRounded } from "@mui/icons-material";
import PostModal from "../../components/post/PostModal";
import { fetchRecommended } from "../../utils/posts";
import { getCurrentUser } from "../../utils/session";
import { getPublicImageUrl } from "../../utils/image";
import { getMediaType } from "../../utils/media";
import { formatCount } from "../../utils/time";

export default function ExplorePosts({ onFindPeople }) {
  const [posts, setPosts] = useState([]);
  const [selectedId, setSelectedId] = useState(null);
  const [loading, setLoading] = useState(true);
  const [error, setError] = useState(false);
  const [hasMore, setHasMore] = useState(true);
  const offset = useRef(0);
  const busy = useRef(false);
  const alive = useRef(false);
  const viewerId = getCurrentUser().id;
  const load = useCallback(async () => {
    if (busy.current) return;
    busy.current = true; setLoading(true); setError(false);
    try {
      const page = await fetchRecommended(viewerId, offset.current, 18);
      if (!alive.current) return;
      offset.current += page.length;
      setPosts((current) => {
        const ids = new Set(current.map((post) => post.id));
        return [...current, ...page.filter((post) => !ids.has(post.id))];
      });
      setHasMore(page.length === 18);
    } catch { if (alive.current) setError(true); }
    finally { busy.current = false; if (alive.current) setLoading(false); }
  }, [viewerId]);
  useEffect(() => { alive.current = true; load(); return () => { alive.current = false; }; }, [load]);
  const selected = posts.find((post) => post.id === selectedId);
  return <>
    <div className="exploreMediaGrid" aria-label="Recommended posts" aria-busy={loading}>
      {posts.map((post) => {
        const type = getMediaType(post.imagePath);
        return <button type="button" className="exploreTile" key={post.id} onClick={() => setSelectedId(post.id)} aria-label={`Open post by ${post.user?.name || "a creator"}`}>
          {post.imagePath && type === "image" ? <img src={getPublicImageUrl(post.imagePath)} alt={post.altText || post.description || "Post photo; description unavailable"} loading="lazy" /> : post.imagePath && type === "video" ? <><video src={getPublicImageUrl(post.imagePath)} muted playsInline preload="metadata" /><PlayArrowRounded className="exploreTileType" /></> : <span className="exploreTileText">{type === "audio" && <MusicNoteRounded />}{post.description || post.musicTitle || "Listen to this"}</span>}
          <span className="exploreTileOverlay"><Favorite /> {formatCount(post.likeCount || 0)}</span>
        </button>;
      })}
      {loading && !posts.length && Array.from({ length: 6 }, (_, i) => <div key={i} className="exploreTile skeleton" />)}
    </div>
    {!loading && !error && !posts.length && <div className="exploreNoPosts"><h2>Your next favorite is out there.</h2><p>Follow people to discover their posts and build a feed that feels like you.</p><button type="button" className="igButton" onClick={onFindPeople}>Find people</button></div>}
    {error && <div className="feedEnd" role="status"><p>Couldn't load recommendations.</p><button type="button" className="igButton" onClick={load}>Try again</button></div>}
    {hasMore && posts.length > 0 && !error && <div className="exploreLoadMore"><button type="button" className="igButton secondary" disabled={loading} onClick={load}>{loading ? "Loading…" : "Discover more"}</button></div>}
    {selected && <PostModal post={selected} onClose={() => setSelectedId(null)} onUpdate={(next) => setPosts((current) => current.map((post) => post.id === next.id ? next : post))} onDelete={(id) => { setPosts((current) => current.filter((post) => post.id !== id)); setSelectedId(null); }} />}
  </>;
}
