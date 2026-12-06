-- RNX Cache Cleaner - https://github.com/Ren0X1/CS2-Cache-Cleaner
-- Copyright (C) Ren0X1. GPL-3.0 with the attribution terms in NOTICE.
--
-- P2P rooms (24 h, with password) and their members. No room traffic goes through the server.
-- key_hash comes from a key derived from the password on the PC; the encryption key never leaves it.

create table rnx.rooms (
  id          uuid primary key default gen_random_uuid(),
  num         smallint not null unique check (num between 1 and 254),
  name        text not null check (char_length(name) between 3 and 32),
  key_hash    bytea not null,
  owner_id    bigint not null references rnx.users (id) on delete cascade,
  created_at  timestamptz not null default now(),
  expires_at  timestamptz not null default now() + interval '24 hours'
);
create unique index rooms_name_key on rnx.rooms (lower(name));
create index rooms_owner_idx on rnx.rooms (owner_id);
create index rooms_expires_idx on rnx.rooms (expires_at);

create table rnx.members (
  user_id     bigint primary key references rnx.users (id) on delete cascade,
  room_id     uuid not null references rnx.rooms (id) on delete cascade,
  host        smallint not null check (host between 1 and 254),
  public_ip   inet,
  public_port integer check (public_port between 1024 and 65535),
  lan_ip      inet,
  lan_port    integer check (lan_port between 1024 and 65535),
  last_seen   timestamptz not null default now(),
  unique (room_id, host)
);
create index members_last_seen_idx on rnx.members (last_seen);

create table rnx.relays (
  url     text primary key check (url ~ '^(tcp|udp)://[A-Za-z0-9.-]+:[0-9]{2,5}$'),
  enabled boolean not null default true
);

alter table rnx.rooms enable row level security;
alter table rnx.members enable row level security;
alter table rnx.relays enable row level security;

create or replace function rnx.cleanup() returns void
language sql volatile set search_path = '' as $$
  delete from rnx.rooms where expires_at <= now();
  delete from rnx.members where last_seen < now() - interval '10 minutes';
  delete from rnx.attempts where at < now() - interval '1 day';
$$;

create function rnx.state(p_user bigint) returns jsonb
language sql stable set search_path = '' as $$
  select jsonb_build_object(
    'ok', true,
    'room', r.id, 'num', r.num, 'name', r.name,
    'owner', r.owner_id = p_user,
    'left', greatest(0, extract(epoch from r.expires_at - now()))::bigint,
    'ip', '10.77.' || r.num || '.' || me.host,
    'public_ip', host(me.public_ip),
    'members', (
      select jsonb_agg(jsonb_build_object(
        'name', u.name,
        'ip', '10.77.' || r.num || '.' || m.host,
        'me', m.user_id = p_user,
        'owner', m.user_id = r.owner_id,
        'online', m.last_seen > now() - interval '75 seconds') order by m.host)
      from rnx.members m join rnx.users u on u.id = m.user_id where m.room_id = r.id),
    'peers', coalesce((
      select jsonb_agg(p.url) from (
        select s.scheme || host(m.public_ip) || ':' || m.public_port as url
          from rnx.members m cross join (values ('udp://'), ('tcp://')) s(scheme)
          where m.room_id = r.id and m.user_id <> p_user and m.public_ip is not null and m.public_port is not null
            and m.public_ip is distinct from me.public_ip and m.last_seen > now() - interval '75 seconds'
        union
        select s.scheme || host(m.lan_ip) || ':' || m.lan_port
          from rnx.members m cross join (values ('udp://'), ('tcp://')) s(scheme)
          where m.room_id = r.id and m.user_id <> p_user and m.lan_ip is not null and m.lan_port is not null
            and m.public_ip = me.public_ip and m.last_seen > now() - interval '75 seconds'
        union
        select url from rnx.relays where enabled
      ) p), '[]'::jsonb))
  from rnx.members me join rnx.rooms r on r.id = me.room_id
  where me.user_id = p_user and r.expires_at > now()
$$;

create function rnx.enter(p_user bigint, p_room uuid) returns jsonb
language plpgsql volatile set search_path = '' as $$
declare v_host int;
begin
  perform 1 from rnx.rooms where id = p_room for update;
  if not found then return rnx.fail('no_room'); end if;
  if exists (select 1 from rnx.members where user_id = p_user and room_id = p_room) then
    update rnx.members set last_seen = now() where user_id = p_user;
    return rnx.state(p_user);
  end if;
  delete from rnx.members where room_id = p_room and last_seen < now() - interval '10 minutes';
  select g into v_host from generate_series(1, 254) g
    where not exists (select 1 from rnx.members m where m.room_id = p_room and m.host = g)
    order by g limit 1;
  if v_host is null then return rnx.fail('full'); end if;
  delete from rnx.members where user_id = p_user;
  insert into rnx.members (user_id, room_id, host, public_ip)
    values (p_user, p_room, v_host, case when family(rnx.client_ip()) = 4 then rnx.client_ip() end);
  return rnx.state(p_user);
end $$;

create function rnx.create_room(p_token text, p_name text, p_key text) returns jsonb
language plpgsql security definer set search_path = '' as $$
declare v bigint := rnx.auth(p_token); v_name text := btrim(p_name); v_num int; v_room uuid;
begin
  if v is null then return rnx.fail('no_user'); end if;
  if v_name is null or char_length(v_name) not between 3 and 32 or v_name ~ '[[:cntrl:]]' then return rnx.fail('bad_room'); end if;
  if p_key is null or p_key !~ '^[0-9a-f]{64}$' then return rnx.fail('bad_key'); end if;
  if rnx.too_many('create', v::text, 20, interval '1 hour') then return rnx.fail('rate'); end if;
  insert into rnx.attempts (kind, who) values ('create', v::text);
  perform pg_advisory_xact_lock(77001);
  delete from rnx.rooms where expires_at <= now();
  if (select count(*) from rnx.rooms where owner_id = v) >= 2 then return rnx.fail('too_many_rooms'); end if;
  if exists (select 1 from rnx.rooms where lower(name) = lower(v_name)) then return rnx.fail('room_taken'); end if;
  select g into v_num from generate_series(1, 254) g
    where not exists (select 1 from rnx.rooms r where r.num = g) order by g limit 1;
  if v_num is null then return rnx.fail('no_rooms_left'); end if;
  insert into rnx.rooms (num, name, key_hash, owner_id)
    values (v_num, v_name, sha256(convert_to(p_key, 'UTF8')), v) returning id into v_room;
  return rnx.enter(v, v_room);
end $$;

create function rnx.join_room(p_token text, p_name text, p_key text) returns jsonb
language plpgsql security definer set search_path = '' as $$
declare v bigint := rnx.auth(p_token); v_ip text := coalesce(host(rnx.client_ip()), '-'); r rnx.rooms;
begin
  if v is null then return rnx.fail('no_user'); end if;
  if rnx.too_many('join', 'u' || v, 10, interval '10 minutes') or rnx.too_many('join', v_ip, 30, interval '10 minutes')
    then return rnx.fail('rate'); end if;
  select * into r from rnx.rooms where lower(name) = lower(btrim(p_name)) and expires_at > now();
  if r.id is null or p_key is null or r.key_hash <> sha256(convert_to(p_key, 'UTF8')) then
    insert into rnx.attempts (kind, who) values ('join', 'u' || v), ('join', v_ip);
    return rnx.fail(case when r.id is null then 'no_room' else 'bad_password' end);
  end if;
  return rnx.enter(v, r.id);
end $$;

create function rnx.sync(p_token text, p_public_port int, p_lan_ip text, p_lan_port int) returns jsonb
language plpgsql security definer set search_path = '' as $$
declare v bigint := rnx.auth(p_token); v_lan inet;
begin
  if v is null then return rnx.fail('no_user'); end if;
  begin v_lan := p_lan_ip::inet; exception when others then v_lan := null; end;
  if v_lan is not null and not (v_lan << '10.0.0.0/8' or v_lan << '172.16.0.0/12' or v_lan << '192.168.0.0/16') then v_lan := null; end if;
  update rnx.members set last_seen = now(),
    public_ip = case when family(rnx.client_ip()) = 4 then rnx.client_ip() end,
    public_port = case when p_public_port between 1024 and 65535 then p_public_port end,
    lan_ip = v_lan,
    lan_port = case when p_lan_port between 1024 and 65535 then p_lan_port end
  where user_id = v;
  return coalesce(rnx.state(v), rnx.fail('not_member'));
end $$;

create function rnx.leave_room(p_token text, p_close boolean) returns jsonb
language plpgsql security definer set search_path = '' as $$
declare v bigint := rnx.auth(p_token);
begin
  if v is null then return rnx.fail('no_user'); end if;
  if p_close then
    delete from rnx.rooms r using rnx.members m where m.user_id = v and r.id = m.room_id and r.owner_id = v;
  end if;
  delete from rnx.members where user_id = v;
  return jsonb_build_object('ok', true);
end $$;

create function rnx.list_rooms(p_token text) returns jsonb
language plpgsql security definer set search_path = '' as $$
declare v bigint := rnx.auth(p_token);
begin
  if v is null then return rnx.fail('no_user'); end if;
  return jsonb_build_object('ok', true, 'rooms', coalesce((
    select jsonb_agg(jsonb_build_object('num', r.num, 'name', r.name, 'owner', u.name, 'mine', r.owner_id = v,
      'left', extract(epoch from r.expires_at - now())::bigint,
      'online', (select count(*) from rnx.members m where m.room_id = r.id and m.last_seen > now() - interval '75 seconds')) order by r.num)
    from rnx.rooms r join rnx.users u on u.id = r.owner_id where r.expires_at > now()), '[]'::jsonb));
end $$;

create function public.p2p_create(p_token text, p_name text, p_key text) returns jsonb
language sql volatile security invoker set search_path = '' as $$ select rnx.create_room(p_token, p_name, p_key) $$;
create function public.p2p_join(p_token text, p_name text, p_key text) returns jsonb
language sql volatile security invoker set search_path = '' as $$ select rnx.join_room(p_token, p_name, p_key) $$;
create function public.p2p_sync(p_token text, p_public_port int default null, p_lan_ip text default null, p_lan_port int default null) returns jsonb
language sql volatile security invoker set search_path = '' as $$ select rnx.sync(p_token, p_public_port, p_lan_ip, p_lan_port) $$;
create function public.p2p_leave(p_token text, p_close boolean default false) returns jsonb
language sql volatile security invoker set search_path = '' as $$ select rnx.leave_room(p_token, p_close) $$;
create function public.p2p_rooms(p_token text) returns jsonb
language sql volatile security invoker set search_path = '' as $$ select rnx.list_rooms(p_token) $$;

revoke all on rnx.rooms, rnx.members, rnx.relays from public, anon, authenticated;
revoke execute on function rnx.state(bigint), rnx.enter(bigint, uuid), rnx.create_room(text, text, text), rnx.join_room(text, text, text),
  rnx.sync(text, int, text, int), rnx.leave_room(text, boolean), rnx.list_rooms(text) from public, anon, authenticated;
grant execute on function rnx.create_room(text, text, text), rnx.join_room(text, text, text),
  rnx.sync(text, int, text, int), rnx.leave_room(text, boolean), rnx.list_rooms(text) to anon;
revoke execute on function public.p2p_create(text, text, text), public.p2p_join(text, text, text),
  public.p2p_sync(text, int, text, int), public.p2p_leave(text, boolean), public.p2p_rooms(text) from public, authenticated;
grant execute on function public.p2p_create(text, text, text), public.p2p_join(text, text, text),
  public.p2p_sync(text, int, text, int), public.p2p_leave(text, boolean), public.p2p_rooms(text) to anon;
