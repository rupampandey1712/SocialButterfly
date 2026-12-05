import { useCallback, useEffect, useState } from "react";
import { Link } from "react-router-dom";
import { showToast } from "../../components/toast/Toaster";
import { apiError } from "../../utils/account";
import { fetchBlockedUsers, unblockUser } from "../../utils/safety";
import { DEFAULT_AVATAR, getPublicImageUrl } from "../../utils/image";

/** Who can see your content, and the people you've blocked. */
export default function AudienceSection({ settings, onSave, Toggle }) {
  const [blocked, setBlocked] = useState(null);
  const [busyId, setBusyId] = useState(null);

  const loadBlocked = useCallback(() => {
    fetchBlockedUsers().then(setBlocked).catch(() => setBlocked([]));
  }, []);
  useEffect(loadBlocked, [loadBlocked]);

  const setPrivate = async (value) => {
    try {
      await onSave({ IsPrivate: value }, value ? "Your account is now private" : "Your account is now public");
    } catch (error) {
      showToast(apiError(error, "Couldn't change your account privacy"));
    }
  };

  const unblock = async (person) => {
    setBusyId(person.id);
    try {
      await unblockUser(person.id);
      setBlocked((list) => list.filter((p) => p.id !== person.id));
      showToast(`${person.name || "Account"} unblocked`);
    } catch (error) {
      showToast(apiError(error, "Couldn't unblock this account"));
    } finally {
      setBusyId(null);
    }
  };

  return (
    <div className="settingsSection">
      <h2>Account privacy</h2>
      <p className="settingsLead">Control who sees your posts and who can reach you.</p>
      <div className="settingsCard">
        <Toggle
          checked={settings.isPrivate}
          onChange={setPrivate}
          label="Private account"
          description="Only your friends can see your posts, stories, comments on your posts, and who you follow. Anyone can still see your name, photo and bio."
        />
      </div>
      <div className="settingsCard settingsInfoCard">
        <strong>Messages from people who aren't your friends</strong>
        <p>They arrive as message requests. You'll see who sent them, but not the messages, until you accept. Declining stops them messaging you.</p>
      </div>

      <h2 className="settingsSubheading">Blocked accounts</h2>
      <p className="settingsLead">Blocked people can't see your profile or content, follow you, add you as a friend or message you. They aren't told that you blocked them.</p>
      <div className="settingsCard">
        {blocked === null ? (
          <div className="igSpinner" />
        ) : blocked.length === 0 ? (
          <p className="settingsEmpty">You haven't blocked anyone.</p>
        ) : (
          <ul className="blockedList">
            {blocked.map((person) => (
              <li key={person.id}>
                <img className="igAvatar" width={40} height={40} src={getPublicImageUrl(person.imagePath)} alt="" onError={(e) => { e.currentTarget.src = DEFAULT_AVATAR; }} />
                <strong>{person.name || "Member"}</strong>
                <button type="button" className="igButton secondary" disabled={busyId === person.id} onClick={() => unblock(person)}>Unblock</button>
              </li>
            ))}
          </ul>
        )}
      </div>
      <p className="settingsLead">See the <Link to="/legal/privacy">Privacy policy</Link> for how reports and blocks are handled.</p>
    </div>
  );
}
