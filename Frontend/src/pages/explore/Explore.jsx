import { useEffect, useState } from "react";
import { Link, useSearchParams } from "react-router-dom";
import ExplorePosts from "./ExplorePosts";
import AskFeed from "./AskFeed";
import { SearchRounded, TravelExploreRounded } from "@mui/icons-material";
import Topbar from "../../components/topbar/Topbar";
import FollowButton from "../../components/follow/FollowButton";
import { fetchPeople } from "../../utils/account";
import { getCurrentUser } from "../../utils/session";
import { formatCount } from "../../utils/time";
import { DEFAULT_AVATAR, getPublicImageUrl } from "../../utils/image";
import "./explore.css";

/** Discover people: everyone on SocialButterfly, most-followed first, with live search. */
export default function Explore() {
  const viewer = getCurrentUser();
  const [query, setQuery] = useState("");
  const [people, setPeople] = useState(null);
  const [params, setParams] = useSearchParams();
  const mode = ["people", "ask"].includes(params.get("tab")) ? params.get("tab") : "posts";

  useEffect(() => {
    if (mode !== "people") return;
    let isActive = true;
    const timer = setTimeout(() => {
      fetchPeople(viewer.id, query.trim())
        .then((data) => isActive && setPeople(data))
        .catch(() => isActive && setPeople([]));
    }, query ? 300 : 0);
    return () => { isActive = false; clearTimeout(timer); };
  }, [query, viewer.id, mode]);

  const others = people?.filter((p) => !p.isSelf) ?? null;

  return (
    <>
      <Topbar />
      <main className="explorePage" id="main-content">
        <header className="exploreHeader igFadeUp">
          <span className="exploreIcon"><TravelExploreRounded /></span>
          <div>
            <h1>Explore</h1>
            <p>{mode === "people" ? "Find friends, creators and new faces to follow." : "A little inspiration. A new perspective. Something for you."}</p>
          </div>
        </header>

        <div className="exploreTabs" aria-label="Explore content">
          <button type="button" aria-pressed={mode === "posts"} onClick={() => setParams({})}>For you</button>
          <button type="button" aria-pressed={mode === "people"} onClick={() => setParams({ tab: "people" })}>People</button>
          <button type="button" aria-pressed={mode === "ask"} onClick={() => setParams({ tab: "ask" })}>Ask your feed</button>
        </div>
        {mode === "posts" ? <ExplorePosts onFindPeople={() => setParams({ tab: "people" })} /> : mode === "ask" ? <AskFeed /> : <>
        <div className="exploreSearch igFadeUp" style={{ animationDelay: "60ms" }}>
          <SearchRounded />
          <input
            value={query}
            onChange={(e) => setQuery(e.target.value)}
            placeholder="Search by name, @username or bio"
            aria-label="Search people"
          />
        </div>

        <div className="exploreGrid">
          {others === null &&
            Array.from({ length: 8 }, (_, i) => (
              <div key={i} className="personCard">
                <div className="skeleton" style={{ width: 88, height: 88, borderRadius: "50%" }} />
                <div className="skeleton" style={{ width: 120, height: 14 }} />
                <div className="skeleton" style={{ width: 80, height: 10 }} />
              </div>
            ))}

          {others?.length === 0 && (
            <p className="exploreEmpty igFadeIn">No one matches “{query}”.</p>
          )}

          {others?.map((person, i) => (
            <article key={person.id} className="personCard igFadeUp" style={{ animationDelay: `${Math.min(i, 12) * 40}ms` }}>
              <Link to={`/profile/${person.id}`} className="personLink">
                <span className="personAvatar">
                  <img
                    className="igAvatar"
                    src={getPublicImageUrl(person.imagePath)}
                    alt=""
                    onError={(e) => { e.currentTarget.src = DEFAULT_AVATAR; }}
                  />
                </span>
                <strong>{person.name}</strong>
                <span className="personHandle">@{person.username}</span>
                {person.information && <span className="personBio">{person.information}</span>}
                <span className="personMeta">
                  {formatCount(person.followersCount)} {person.followersCount === 1 ? "follower" : "followers"}
                  {person.followsYou && " · Follows you"}
                </span>
              </Link>
              <FollowButton user={person} isFollowing={person.isFollowing} followsYou={person.followsYou} />
            </article>
          ))}
        </div>
        </>}
      </main>
    </>
  );
}
