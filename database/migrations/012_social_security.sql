begin;
delete from uno.live_room_invitations where expires_at <= now();
delete from uno.live_room_invitations a using uno.live_room_invitations b
where a.sender_id=b.sender_id and a.recipient_id=b.recipient_id and a.room_code=b.room_code
and (a.created_at,a.id)<(b.created_at,b.id);
create unique index if not exists live_invite_unique on uno.live_room_invitations(sender_id,recipient_id,room_code);
create index if not exists live_invite_expiry_idx on uno.live_room_invitations(expires_at);
create index if not exists friendships_recipient_idx on uno.friendships(recipient_id);
commit;
