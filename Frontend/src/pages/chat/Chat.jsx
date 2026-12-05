import axios from "axios";
import { ArrowBackRounded, EditOutlined, InfoOutlined, MarkEmailUnreadOutlined, MoreHorizRounded, SearchRounded, SendOutlined } from "@mui/icons-material";
import { Fragment, useCallback, useEffect, useMemo, useRef, useState } from "react";
import { Link, useSearchParams } from "react-router-dom";
import EmojiPicker from "../../components/emoji/EmojiPicker";
import { useChatInbox } from "../../components/chat/ChatInboxProvider";
import Topbar from "../../components/topbar/Topbar";
import { getPublicImageUrl, DEFAULT_AVATAR } from "../../utils/image";
import { getApiUrl } from "../../utils/api";
import { moveFocusWithKey } from "../../utils/keyboard";
import { parseApiDate, timeAgo } from "../../utils/time";
import { getCurrentUser } from "../../utils/session";
import useAttachment, { messagePreview } from "../../components/attachments/useAttachment";
import AttachmentPicker, { AttachmentPreview } from "../../components/attachments/AttachmentPicker";
import AttachmentMedia from "../../components/attachments/AttachmentMedia";
import { apiError } from "../../utils/account";
import AnimatedModal from "../../components/modal/AnimatedModal";
import { showToast } from "../../components/toast/Toaster";
import { BlockDialog, ReportDialog } from "../../components/safety/SafetyDialogs";
import "../../components/safety/safety.css";
import "./chat.css";

// Conversation permission, from GET /api/Chat/with/{id}/status.
const LOCKED_STATES = new Set(["RequestReceived", "Blocked"]);

// Fallback only: while the real-time connection is up, pushed events replace polling.
const pollIntervalMs = 3000;
const noSubscription = () => () => {};

const createMessageId = () => (
  globalThis.crypto?.randomUUID?.()
    ?? `${Date.now()}-${Math.random().toString(16).slice(2)}`
);

const formatTime = (value) => new Intl.DateTimeFormat(undefined, {
  hour: "numeric",
  minute: "2-digit",
}).format(parseApiDate(value));

const sameDay = (left, right) => parseApiDate(left).toDateString() === parseApiDate(right).toDateString();
const sameGroup = (left, right) => left && right && left.senderId === right.senderId
  && sameDay(left.sentAt, right.sentAt)
  && Math.abs(parseApiDate(right.sentAt) - parseApiDate(left.sentAt)) < 5 * 60 * 1000;
const formatDay = (value) => {
  const date = parseApiDate(value);
  const today = new Date();
  if (date.toDateString() === today.toDateString()) return "Today";
  const yesterday = new Date(today);
  yesterday.setDate(today.getDate() - 1);
  if (date.toDateString() === yesterday.toDateString()) return "Yesterday";
  return new Intl.DateTimeFormat(undefined, { month: "short", day: "numeric", ...(date.getFullYear() !== today.getFullYear() ? { year: "numeric" } : {}) }).format(date);
};

export default function Chat() {
  const attachment = useAttachment();
  const [searchParams, setSearchParams] = useSearchParams();
  const inbox = useChatInbox();
  const subscribe = inbox.subscribe ?? noSubscription;
  const realtime = Boolean(inbox.connected);
  const queryUserId = searchParams.get("userId");
  const currentUserId = Number(sessionStorage.getItem("Id"));
  // Auth travels in the HttpOnly session cookie; no token is visible to page scripts.
  const [contacts, setContacts] = useState([]);
  const [contactQuery, setContactQuery] = useState("");
  const [selectedContact, setSelectedContact] = useState(null);
  const [messages, setMessages] = useState([]);
  const [pendingMessages, setPendingMessages] = useState([]);
  const [draft, setDraft] = useState("");
  const [isSending, setIsSending] = useState(false);
  const [isLoading, setIsLoading] = useState(false);
  const [error, setError] = useState("");
  const [listTab, setListTab] = useState("messages");
  // Status of the selected conversation. `contactId` ties it to the contact it was loaded for, so a
  // newly selected request never loads messages using the previous contact's state.
  const [thread, setThread] = useState({ contactId: null, state: "Loading", pendingCount: 0 });
  const [safety, setSafety] = useState(null); // { kind: "menu" | "report" | "block" | "message", message? }
  const [isResponding, setIsResponding] = useState(false);
  const draftRef = useRef(null);
  const searchRef = useRef(null);
  const messagesRef = useRef(null);
  const selectedIdRef = useRef(null);
  selectedIdRef.current = selectedContact?.id;
  const threadRef = useRef(null);
  threadRef.current = thread;
  const requestVersion = useRef(0);
  const lastSend = useRef(null);
  const activeRequest = useRef(null);
  const requests = useMemo(() => (inbox.requests ?? []).map((row) => ({ id: row.userId, name: row.name, imagePath: row.imagePath, ...row })), [inbox.requests]);
  const orderedContacts = useMemo(() => {
    const recent = inbox.conversations.map((row) => ({ id: row.userId, name: row.name, imagePath: row.imagePath, ...row }));
    const ids = new Set([...recent, ...requests].map((row) => row.id));
    return [...recent, ...contacts.filter((person) => !ids.has(person.id))];
  }, [contacts, inbox.conversations, requests]);

  const authConfig = useMemo(() => ({}), []);

  useEffect(() => {
    if (!Number.isInteger(currentUserId) || currentUserId <= 0) {
      return;
    }

    axios.get(getApiUrl("/api/Account/Get"), authConfig)
      .then((response) => {
        const list = (response.data ?? []).filter((user) => user.id !== currentUserId);
        setContacts(list);

      })
      .catch(() => setError("Unable to load people to chat with."));
  }, [authConfig, currentUserId]);

  useEffect(() => {
    const matched = queryUserId ? [...orderedContacts, ...requests].find((person) => person.id === Number(queryUserId)) : null;
    if (matched) setSelectedContact((current) => !queryUserId && current ? current : current?.id === matched.id ? current : matched);
  }, [queryUserId, orderedContacts, requests]);

  useEffect(() => { setMessages([]); setPendingMessages([]); setDraft(""); setError(""); attachment.remove(); }, [selectedContact?.id]);

  const loadStatus = useCallback(async (contactId) => {
    try {
      const { data } = await axios.get(getApiUrl(`/api/Chat/with/${contactId}/status`));
      if (selectedIdRef.current === contactId) setThread({ contactId, state: data.state, pendingCount: data.pendingCount ?? 0 });
      return data.state;
    } catch {
      // Status unavailable: try loading anyway. The API still refuses unaccepted requests (403).
      if (selectedIdRef.current === contactId) setThread({ contactId, state: "Unknown", pendingCount: 0 });
      return null;
    }
  }, []);

  useEffect(() => {
    if (!selectedContact) return;
    loadStatus(selectedContact.id);
  }, [selectedContact?.id, loadStatus]);

  const markRead = useCallback(async (contactId) => {
    await axios.put(getApiUrl(`/api/Chat/with/${contactId}/read`), {}, authConfig);
    inbox.refresh();
  }, [authConfig, inbox.refresh]);

  const loadConversation = useCallback(async () => {
    if (!selectedContact) {
      return;
    }

    const contactId = selectedContact.id;
    if (thread.contactId !== contactId || LOCKED_STATES.has(thread.state)) return;
    if (activeRequest.current?.contactId === contactId) return;
    const flight = { contactId };
    activeRequest.current = flight;
    const version = ++requestVersion.current;
    try {
      setIsLoading(true);
      const response = await axios.get(
        getApiUrl(`/api/Chat/with/${selectedContact.id}?limit=100`),
        authConfig,
      );
      const deliveredMessages = response.data ?? [];
      if (selectedIdRef.current !== contactId || version !== requestVersion.current) return;
      setMessages(deliveredMessages);
      setPendingMessages((pending) => pending.filter(
        (pendingMessage) => !deliveredMessages.some(
          (message) => message.messageId === pendingMessage.messageId,
        ),
      ));

      if (document.visibilityState === "visible" && deliveredMessages.some(
        (message) => message.receiverId === currentUserId && !message.isRead,
      )) {
        await markRead(contactId);
      }
      setError("");
    } catch (err) {
      if (err?.response?.status === 403) { loadStatus(contactId); return; }
      if (selectedIdRef.current === contactId && version === requestVersion.current) setError("Conversation updates are temporarily unavailable. Retrying…");
    } finally {
      if (activeRequest.current === flight) activeRequest.current = null;
      if (selectedIdRef.current === contactId && version === requestVersion.current) setIsLoading(false);
    }
  }, [authConfig, currentUserId, selectedContact, markRead, thread.contactId, thread.state, loadStatus]);

  useEffect(() => {
    // Also re-runs when the real-time connection comes up or reconnects: a catch-up fetch.
    loadConversation();
    if (!selectedContact) {
      return undefined;
    }

    const timer = realtime ? null : window.setInterval(loadConversation, pollIntervalMs);
    const visible = () => { if (document.visibilityState === "visible") loadConversation(); };
    document.addEventListener("visibilitychange", visible);
    return () => { ++requestVersion.current; if (timer) window.clearInterval(timer); document.removeEventListener("visibilitychange", visible); };
  }, [loadConversation, selectedContact, realtime]);

  // Pushed chat events for the open conversation (from ChatInboxProvider's SignalR connection).
  useEffect(() => subscribe((type, payload) => {
    const contactId = selectedIdRef.current;
    if (!contactId || !payload) return;
    if (type === "MessageCreated") {
      const otherId = payload.senderId === currentUserId ? payload.receiverId : payload.senderId;
      if (otherId !== contactId) return;
      setMessages((list) => list.some((message) => message.messageId === payload.messageId)
        ? list.map((message) => (message.messageId === payload.messageId ? payload : message))
        : [...list, payload]);
      setPendingMessages((pending) => pending.filter((message) => message.messageId !== payload.messageId));
      // A reply to a request we sent (or one we accepted elsewhere) opens the conversation.
      if (threadRef.current?.state !== "Open") loadStatus(contactId);
      if (payload.receiverId === currentUserId && !payload.isRead && document.visibilityState === "visible") {
        markRead(contactId).catch(() => {});
      }
    } else if (type === "MessagesRead" && payload.readerId === contactId) {
      setMessages((list) => list.map((message) => (message.senderId === currentUserId && !message.isRead ? { ...message, isRead: true } : message)));
    } else if (type === "ConversationChanged" && payload.userId === contactId) {
      // A new thread state re-creates loadConversation, which the effect above then runs.
      loadStatus(contactId);
    }
  }), [subscribe, currentUserId, loadStatus, markRead]);

  const visibleMessages = useMemo(() => {
    const uniqueMessages = new Map();
    [...messages, ...pendingMessages].forEach((message) => {
      uniqueMessages.set(message.messageId, message);
    });

    return [...uniqueMessages.values()].sort(
      (left, right) => parseApiDate(left.sentAt) - parseApiDate(right.sentAt),
    );
  }, [messages, pendingMessages]);

  useEffect(() => { messagesRef.current?.scrollTo?.({ top: messagesRef.current.scrollHeight, behavior: "smooth" }); }, [visibleMessages.length, selectedContact?.id]);

  useEffect(() => {
    if (!draftRef.current) return;
    draftRef.current.style.height = "auto";
    draftRef.current.style.height = `${Math.min(draftRef.current.scrollHeight, 120)}px`;
  }, [draft, selectedContact?.id]);

  const selectContact = (contact) => {
    if (isSending) return;
    setSearchParams({ userId: String(contact.id) }, { replace: true });
    setSelectedContact(contact);
    setMessages([]);
    setPendingMessages([]);
    setError("");
  };

  const sendMessage = async (event) => {
    event.preventDefault();
    const content = draft.trim();
    if ((!content && !attachment.file) || !selectedContact || isSending) {
      return;
    }

    const sameAttempt = lastSend.current?.receiverId === selectedContact.id && lastSend.current?.content === content && lastSend.current?.file === attachment.file;
    const messageId = sameAttempt ? lastSend.current.messageId : createMessageId();
    lastSend.current = { receiverId: selectedContact.id, content, file: attachment.file, messageId };
    const optimisticMessage = {
      messageId,
      senderId: currentUserId,
      receiverId: selectedContact.id,
      content,
      sentAt: new Date().toISOString(),
      isPending: true,
      attachment: attachment.preview,
    };

    setPendingMessages((pending) => [...pending, optimisticMessage]);
    setDraft("");
    setIsSending(true);

    try {
      const media = await attachment.upload();
      if (media) setPendingMessages((pending) => pending.map((message) => message.messageId === messageId ? { ...message, attachment: media } : message));
      await axios.post(getApiUrl("/api/Chat"), {
        receiverId: selectedContact.id,
        content,
        clientMessageId: messageId,
        ...(media ? { attachmentId: media.id } : {}),
      }, authConfig);
      attachment.clear();
      lastSend.current = null;
      await loadStatus(selectedContact.id);
      await loadConversation();
      inbox.refresh();
    } catch (error) {
      setPendingMessages((pending) => pending.filter((message) => message.messageId !== messageId));
      setDraft(content);
      setError(apiError(error, "Your message could not be sent. Please try again."));
      loadStatus(selectedContact.id);
    } finally {
      setIsSending(false);
    }
  };

  const respond = async (accept) => {
    if (!selectedContact || isResponding) return;
    setIsResponding(true);
    try {
      await axios.post(getApiUrl(`/api/Chat/requests/${selectedContact.id}/${accept ? "accept" : "decline"}`));
      inbox.refresh();
      if (accept) {
        setThread({ contactId: selectedContact.id, state: "Open", pendingCount: 0 });
        setListTab("messages");
        showToast(`You can now chat with ${selectedContact.name || "this member"}`);
      } else {
        showToast("Request declined. They can't message you again unless you message them.");
        closeThread();
      }
    } catch (err) {
      showToast(apiError(err, "Couldn't update this request"));
    } finally {
      setIsResponding(false);
    }
  };

  const closeThread = () => { setSearchParams({}, { replace: true }); setSelectedContact(null); };
  const threadState = thread.contactId === selectedContact?.id ? thread.state : "Loading";
  const notice = {
    RequestSent: `Message request sent. ${selectedContact?.name || "They"} will see your messages after accepting.`,
    None: `You aren't friends with ${selectedContact?.name || "this member"}, so your first message will arrive as a request.`,
    Declined: `${selectedContact?.name || "This member"} isn't accepting messages from you.`,
    DeclinedByMe: "You declined this request. Sending a message will accept it.",
  }[threadState];

  return (
    <div className="chatPage">
      <Topbar />
      <main className={`chatShell ${selectedContact ? "isThreadOpen" : ""}`} id="main-content">
        <aside className="chatContacts" aria-label="Chat contacts">
          <div className="chatContactsHeader">
            <div>
              <p>{getCurrentUser().username || getCurrentUser().name || "Messages"}</p>
              <span>{inbox.unreadCount ? `${inbox.unreadCount} unread messages` : "Your recent conversations"}</span>
            </div>
            <button type="button" className="igIconButton chatNewMessage" aria-label="New message" onClick={() => searchRef.current?.focus()}><EditOutlined /></button>
          </div>
          <label className="chatSearch"><SearchRounded aria-hidden="true" /><input ref={searchRef} type="search" aria-label="Search conversations" placeholder="Search" value={contactQuery} onChange={(event) => setContactQuery(event.target.value)} /></label>
          <div className="chatListTabs" role="tablist" aria-label="Inbox">
            <button type="button" role="tab" aria-selected={listTab === "messages"} className={listTab === "messages" ? "isActive" : ""} onClick={() => setListTab("messages")}>
              Messages{inbox.unreadCount ? ` (${inbox.unreadCount})` : ""}
            </button>
            <button type="button" role="tab" aria-selected={listTab === "requests"} className={listTab === "requests" ? "isActive" : ""} onClick={() => setListTab("requests")}>
              Requests{requests.length ? ` (${requests.length})` : ""}
            </button>
          </div>
          {listTab === "requests" ? (
            <div className="chatContactList" onKeyDown={(event) => moveFocusWithKey(event, ".chatContact")}>
              <p className="chatRequestsHint">People who aren't your friends. They won't know you've seen their request unless you accept.</p>
              {requests.map((contact) => (
                <button key={contact.id} type="button" className={`chatContact hasUnread ${selectedContact?.id === contact.id ? "isSelected" : ""}`} onClick={() => selectContact(contact)} disabled={isSending}>
                  <img src={getPublicImageUrl(contact.imagePath)} alt="" onError={(e) => { e.currentTarget.src = DEFAULT_AVATAR; }} />
                  <span className="chatContactText"><strong>{contact.name || "SocialButterfly member"}</strong>
                    <small><span>Wants to send you a message</span>{contact.lastMessage?.sentAt && <time dateTime={parseApiDate(contact.lastMessage.sentAt).toISOString()}>{timeAgo(contact.lastMessage.sentAt)}</time>}</small>
                  </span>
                </button>
              ))}
              {requests.length === 0 && <p className="chatEmptyContacts">No message requests.</p>}
            </div>
          ) : (
          <div className="chatContactList" onKeyDown={(event) => moveFocusWithKey(event, ".chatContact")}>
            {orderedContacts.filter((contact) => (contact.name || contact.username || "").toLowerCase().includes(contactQuery.toLowerCase().trim())).map((contact) => (
              <button
                key={contact.id}
                type="button"
                className={`chatContact ${selectedContact?.id === contact.id ? "isSelected" : ""} ${contact.unreadCount ? "hasUnread" : ""}`}
                onClick={() => selectContact(contact)}
                disabled={isSending}
                aria-current={selectedContact?.id === contact.id ? "true" : undefined}
                aria-label={`${contact.name || "Member"}${contact.unreadCount ? `, ${contact.unreadCount} unread messages` : ""}`}
              >
                <img
                  src={getPublicImageUrl(contact.imagePath)}
                  alt=""
                  onError={(e) => { e.currentTarget.src = DEFAULT_AVATAR; }}
                />
                <span className="chatContactText"><strong>{contact.name || contact.email || "SocialButterfly member"}</strong>
                  {contact.lastMessage && <small><span>{contact.lastMessage.senderId === currentUserId ? "You: " : ""}{messagePreview(contact.lastMessage)}</span>{contact.lastMessage.sentAt && <time dateTime={parseApiDate(contact.lastMessage.sentAt).toISOString()}>{timeAgo(contact.lastMessage.sentAt)}</time>}</small>}
                  {!contact.lastMessage && <small>Start a conversation</small>}
                  {contact.state === "RequestSent" && <small className="chatRequestTag">Request sent</small>}
                </span>
                {contact.unreadCount > 0 && <b className="chatUnreadBadge" aria-hidden="true">{contact.unreadCount}</b>}
              </button>
            ))}
            {orderedContacts.length === 0 && <p className="chatEmptyContacts">No other members are available yet.</p>}
            {orderedContacts.length > 0 && !orderedContacts.some((contact) => (contact.name || contact.username || "").toLowerCase().includes(contactQuery.toLowerCase().trim())) && <p className="chatEmptyContacts">No conversations found.</p>}
            {inbox.error && <p className="chatEmptyContacts" role="status">{inbox.error}</p>}
          </div>
          )}
        </aside>

        <section className="chatThread" aria-live="polite">
          {!selectedContact ? (
            <div className="chatWelcome">
              <SendOutlined />
              <h1>Your conversations live here</h1>
              <p>A quick hello can go a long way. Pick someone to start a conversation.</p>
              <button type="button" className="igButton" onClick={() => searchRef.current?.focus()}>Send a message</button>
            </div>
          ) : (
            <>
              <header className="chatThreadHeader">
                <button type="button" className="igIconButton chatBack" aria-label="Back to messages" onClick={closeThread}><ArrowBackRounded /></button>
                <Link className="chatThreadPerson" to={`/profile/${selectedContact.id}`}>
                <img
                  src={getPublicImageUrl(selectedContact.imagePath)}
                  alt=""
                  onError={(e) => { e.currentTarget.src = DEFAULT_AVATAR; }}
                />
                <div>
                  <h1>{selectedContact.name || selectedContact.email}</h1>
                  <p>SocialButterfly · Direct message</p>
                </div>
                </Link>
                <Link className="igIconButton chatProfileAction" to={`/profile/${selectedContact.id}`} aria-label={`View ${selectedContact.name || "member"}'s profile`} title="View profile"><InfoOutlined /></Link>
                <button type="button" className="igIconButton" onClick={() => setSafety({ kind: "menu" })} aria-label={`More options for ${selectedContact.name || "this conversation"}`}><MoreHorizRounded /></button>
              </header>

              {threadState === "RequestReceived" ? (
                <div className="chatRequestPanel">
                  <img src={getPublicImageUrl(selectedContact.imagePath)} alt="" onError={(e) => { e.currentTarget.src = DEFAULT_AVATAR; }} />
                  <h2>{selectedContact.name || "This member"} wants to send you a message</h2>
                  <p><MarkEmailUnreadOutlined fontSize="small" /> {thread.pendingCount === 1 ? "1 message is" : `${thread.pendingCount} messages are`} waiting. You'll see {thread.pendingCount === 1 ? "it" : "them"} if you accept.</p>
                  <p className="chatRequestFine">You aren't friends. They won't know you've seen this request unless you accept.</p>
                  <div className="chatRequestButtons">
                    <button type="button" className="igButton" disabled={isResponding} onClick={() => respond(true)}>Accept</button>
                    <button type="button" className="igButton secondary" disabled={isResponding} onClick={() => respond(false)}>Decline</button>
                  </div>
                  <div className="chatRequestButtons">
                    <button type="button" className="safetyAction" onClick={() => setSafety({ kind: "block" })}>Block</button>
                    <button type="button" className="safetyAction" onClick={() => setSafety({ kind: "report" })}>Report</button>
                  </div>
                </div>
              ) : threadState === "Blocked" ? (
                <div className="chatRequestPanel"><h2>This conversation is unavailable</h2><p>You can't message this account.</p></div>
              ) : (<>

              <div className="chatMessages" ref={messagesRef}>
                <div className="chatConversationIntro">
                  <img src={getPublicImageUrl(selectedContact.imagePath)} alt="" onError={(event) => { event.currentTarget.src = DEFAULT_AVATAR; }} />
                  <strong>{selectedContact.name || selectedContact.email}</strong>
                  <span>{selectedContact.username ? `@${selectedContact.username}` : "SocialButterfly"}</span>
                  <Link to={`/profile/${selectedContact.id}`}>View profile</Link>
                </div>
                {visibleMessages.length === 0 && (
                  <p className="chatThreadEmpty">{isLoading ? "Loading conversation…" : "No messages yet. Say hello."}</p>
                )}
                {visibleMessages.map((message, index) => {
                  const isMine = message.senderId === currentUserId;
                  const previous = visibleMessages[index - 1];
                  const next = visibleMessages[index + 1];
                  const groupStart = !sameGroup(previous, message);
                  const groupEnd = !sameGroup(message, next) || message.isPending;
                  return (
                    <Fragment key={message.messageId}>
                    {(!previous || !sameDay(previous.sentAt, message.sentAt)) && <div className="chatDateSeparator"><time dateTime={parseApiDate(message.sentAt).toISOString()}>{formatDay(message.sentAt)}</time></div>}
                    <article
                      className={`chatMessage ${isMine ? "isMine" : ""} ${groupStart ? "isGroupStart" : ""} ${groupEnd ? "isGroupEnd" : ""}`}
                    >
                      {!isMine && <img className={`chatMessageAvatar ${groupEnd ? "" : "isGrouped"}`} src={getPublicImageUrl(selectedContact.imagePath)} alt="" onError={(event) => { event.currentTarget.src = DEFAULT_AVATAR; }} />}
                      <div className="chatMessageBody">
                      <div className={`chatBubble ${message.attachment && !message.content ? "isMediaOnly" : ""}`}>
                      {message.content && <p>{message.content.split(/(https?:\/\/[^\s]+)/g).map((part, index) => {
                        try {
                          const link = new URL(part);
                          if (link.origin === window.location.origin && /^\/p\/\d+$/.test(link.pathname)) return <Link key={index} to={link.pathname} className="chatSharedPost">View shared post ↗</Link>;
                        } catch { /* Ordinary message text. */ }
                        return part;
                      })}</p>}
                      <AttachmentMedia attachment={message.attachment} />
                      </div>
                      {groupEnd && <div className="chatMessageMeta">
                        <time dateTime={parseApiDate(message.sentAt).toISOString()}>{formatTime(message.sentAt)}</time>
                        {message.isPending ? " · Queued" : isMine && message.isRead ? " · Read" : ""}
                        {!isMine && message.id && <button type="button" className="chatReportMessage" onClick={() => setSafety({ kind: "message", message })} aria-label="Report this message">Report</button>}
                      </div>}
                      </div>
                    </article>
                    </Fragment>
                  );
                })}
              </div>

              {notice && <p className={`chatNotice ${threadState === "Declined" ? "isWarning" : ""}`} role="status">{notice}</p>}
              {threadState !== "Declined" && <form className="chatComposer" onSubmit={sendMessage}>
                <AttachmentPreview value={attachment} disabled={isSending} />
                <div className="chatComposerRow">
                <EmojiPicker value={draft} onChange={setDraft} inputRef={draftRef} maxLength={2000} disabled={isSending} />
                <label className="visually-hidden" htmlFor="chat-message">Message</label>
                <textarea
                  ref={draftRef}
                  id="chat-message"
                  value={draft}
                  maxLength={2000}
                  rows="1"
                  placeholder="Message…"
                  onChange={(event) => setDraft(event.target.value)}
                  onKeyDown={(event) => {
                    if (event.key === "Enter" && !event.shiftKey && !event.nativeEvent.isComposing && !event.repeat) {
                      event.preventDefault();
                      sendMessage(event);
                    }
                  }}
                />
                <AttachmentPicker value={attachment} disabled={isSending} showPreview={false} />
                <button type="submit" disabled={(!draft.trim() && !attachment.file) || isSending} aria-label="Send message">
                  {isSending ? "…" : "Send"}
                </button>
                </div>
              </form>}
              </>)}
            </>
          )}
          {error && <p className="chatError" role="status">{error}</p>}
        </section>
      </main>
      {safety?.kind === "menu" && selectedContact && (
        <AnimatedModal onClose={() => setSafety(null)} showClose={false} className="postOptions" label="Conversation options">
          {(close) => (
            <>
              <button type="button" className="postOption danger" onClick={() => setSafety({ kind: "report" })}>Report {selectedContact.name || "account"}</button>
              <button type="button" className="postOption danger" onClick={() => setSafety({ kind: "block" })}>Block {selectedContact.name || "account"}</button>
              <button type="button" className="postOption" onClick={close}>Cancel</button>
            </>
          )}
        </AnimatedModal>
      )}
      {safety?.kind === "report" && selectedContact && (
        <ReportDialog targetType="User" targetId={selectedContact.id} subject={selectedContact.name} onClose={() => setSafety(null)} onBlock={() => setSafety({ kind: "block" })} />
      )}
      {safety?.kind === "message" && selectedContact && (
        <ReportDialog targetType="Message" targetId={safety.message.id} subject={selectedContact.name} onClose={() => setSafety(null)} onBlock={() => setSafety({ kind: "block" })} />
      )}
      {safety?.kind === "block" && selectedContact && (
        <BlockDialog user={selectedContact} onClose={() => setSafety(null)} onBlocked={() => { inbox.refresh(); closeThread(); }} />
      )}
    </div>
  );
}
