import "./feed.css";
import AllPost from "../post/allPosts";
import Stories from "../stories/Stories";
import { useEffect, useState } from "react";
import { FOLLOW_CHANGED_EVENT } from "../../utils/account";
import { AddBoxOutlined } from "@mui/icons-material";
import CreatePostModal from "../createPost/CreatePostModal";


export default function Feeds() {
  const [mode, setMode] = useState("recommended");
  const [revision, setRevision] = useState(0);
  const [creating, setCreating] = useState(false);
  useEffect(() => {
    const refresh = () => setRevision((value) => value + 1);
    window.addEventListener(FOLLOW_CHANGED_EVENT, refresh);
    return () => window.removeEventListener(FOLLOW_CHANGED_EVENT, refresh);
  }, []);
  return (
    <main className="feed" id="main-content">
      <div className="feedWrapper">
        <header className="feedToolbar">
        <div className="feedModes" aria-label="Feed order">
          <button type="button" aria-pressed={mode === "recommended"} onClick={() => setMode("recommended")}>For you</button>
          <button type="button" aria-pressed={mode === "recent"} onClick={() => setMode("recent")}>Latest</button>
        </div>
          <button className="igLinkButton feedNewPost" type="button" onClick={() => setCreating(true)}><AddBoxOutlined fontSize="small" /> New post</button>
        </header>
        <Stories />
        <AllPost key={`${mode}-${revision}`} mode={mode} />
      </div>
      {creating && <CreatePostModal onClose={() => setCreating(false)} />}
    </main>
  );
}
