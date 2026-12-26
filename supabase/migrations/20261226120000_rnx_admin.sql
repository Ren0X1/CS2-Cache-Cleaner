-- RNX 5.8.0: activacion comprobada en el servidor, bajas y panel de administracion.
--
-- Los codigos (general y de admin) son TOTP de 6 digitos. Sus secretos estan en Supabase Vault con los nombres
-- rnx_code (general), rnx_admin (admin) y rnx_migrate (el general de las versiones anteriores, solo para que los PCs
-- que ya estaban activados se registren solos). No estan en este archivo ni en la app.
-- Las tablas no se leen desde fuera: todo pasa por funciones que comprueban la clave del PC.

-- ---------------------------------------------------------------------------------------------------------------
--  Datos
-- ---------------------------------------------------------------------------------------------------------------
alter table rnx.users alter column name drop not null;
alter table rnx.users
  add column if not exists active boolean not null default true,
  add column if not exists activated_at timestamptz,          -- null = registrado antes de la 5.8.0, sin comprobar
  add column if not exists revoked_at timestamptz,
  add column if not exists revoked_by text check (revoked_by in ('admin', 'idle')),
  add column if not exists is_admin boolean not null default false,
  add column if not exists admin_on boolean not null default false,
  add column if not exists beta boolean not null default false,
  add column if not exists no_p2p boolean not null default false,
  add column if not exists version text,
  add column if not exists pc text,
  add column if not exists machine bytea;
create index if not exists users_machine on rnx.users (machine);

create table if not exists rnx.config (key text primary key, value text not null);
insert into rnx.config values ('min_version', ''), ('offline_days', '30'), ('admin_step', '0'),
  ('migrate_until', (now() + interval '120 days')::text)
on conflict (key) do nothing;

create table if not exists rnx.invites (
  id bigint generated always as identity primary key,
  code text not null unique,
  note text,
  created_by bigint references rnx.users (id) on delete set null,
  created_at timestamptz not null default now(),
  expires_at timestamptz not null,
  used_by bigint references rnx.users (id) on delete set null,
  used_at timestamptz,
  revoked boolean not null default false
);

create table if not exists rnx.notices (
  id bigint generated always as identity primary key,
  text text not null,
  level text not null default 'info' check (level in ('info', 'important')),
  created_by bigint references rnx.users (id) on delete set null,
  created_at timestamptz not null default now(),
  expires_at timestamptz,
  active boolean not null default true
);

create table if not exists rnx.logs (
  id bigint generated always as identity primary key,
  user_id bigint references rnx.users (id) on delete cascade,
  message text,
  version text,
  body text not null,
  created_at timestamptz not null default now(),
  seen boolean not null default false
);

create table if not exists rnx.audit (
  id bigint generated always as identity primary key,
  admin_id bigint references rnx.users (id) on delete set null,
  action text not null,
  target text,
  at timestamptz not null default now()
);

alter table rnx.config enable row level security;
alter table rnx.invites enable row level security;
alter table rnx.notices enable row level security;
alter table rnx.logs enable row level security;
alter table rnx.audit enable row level security;

-- ---------------------------------------------------------------------------------------------------------------
--  Codigos TOTP (RFC 6238, SHA-1, 30 s, 6 digitos: lo mismo que Google Authenticator y que Activation.cs)
-- ---------------------------------------------------------------------------------------------------------------
create or replace function rnx.b32(p text) returns bytea language plpgsql immutable set search_path = '' as $$
declare a text := 'ABCDEFGHIJKLMNOPQRSTUVWXYZ234567'; bits int := 0; val bigint := 0; r bytea := ''::bytea; c text; idx int;
begin
  for i in 1 .. length(p) loop
    c := upper(substr(p, i, 1));
    continue when c in ('=', ' ');
    idx := strpos(a, c) - 1;
    if idx < 0 then raise exception 'base32'; end if;
    val := (val << 5) | idx; bits := bits + 5;
    if bits >= 8 then
      bits := bits - 8;
      r := r || set_byte('\x00'::bytea, 0, ((val >> bits) & 255)::int);
      val := val & ((1::bigint << bits) - 1);
    end if;
  end loop;
  return r;
end $$;

create or replace function rnx.b32enc(p bytea) returns text language plpgsql immutable set search_path = '' as $$
declare a text := 'ABCDEFGHIJKLMNOPQRSTUVWXYZ234567'; bits int := 0; val bigint := 0; r text := '';
begin
  for i in 0 .. length(p) - 1 loop
    val := (val << 8) | get_byte(p, i); bits := bits + 8;
    while bits >= 5 loop
      bits := bits - 5;
      r := r || substr(a, ((val >> bits) & 31)::int + 1, 1);
    end loop;
    val := val & ((1::bigint << bits) - 1);
  end loop;
  if bits > 0 then r := r || substr(a, ((val << (5 - bits)) & 31)::int + 1, 1); end if;
  return r;
end $$;

create or replace function rnx.totp(k bytea, s bigint) returns text language plpgsql immutable set search_path = '' as $$
declare h bytea := extensions.hmac(int8send(s), k, 'sha1'); o int := get_byte(h, 19) & 15;
begin
  return lpad(((((get_byte(h, o) & 127)::bigint << 24) | (get_byte(h, o + 1)::bigint << 16)
               | (get_byte(h, o + 2)::bigint << 8) | get_byte(h, o + 3)::bigint) % 1000000)::text, 6, '0');
end $$;

create or replace function rnx.secret(p_name text) returns text language sql stable security definer set search_path = '' as $$
  select decrypted_secret from vault.decrypted_secrets where name = p_name limit 1
$$;

-- Paso de 30 s en el que vale el codigo (se acepta uno de margen a cada lado), o null
create or replace function rnx.code_step(p_name text, p_code text) returns bigint language plpgsql stable set search_path = '' as $$
declare s text := rnx.secret(p_name); k bytea; now_s bigint := floor(extract(epoch from now()) / 30);
begin
  if s is null or p_code !~ '^[0-9]{6}$' then return null; end if;
  k := rnx.b32(s);
  for d in -1 .. 1 loop
    if rnx.totp(k, now_s + d) = p_code then return now_s + d; end if;
  end loop;
  return null;
end $$;

-- Codigo de admin: ademas no se puede usar dos veces el mismo
create or replace function rnx.admin_code_ok(p_code text) returns boolean language plpgsql set search_path = '' as $$
declare st bigint := rnx.code_step('rnx_admin', p_code);
begin
  if st is null then return false; end if;
  update rnx.config set value = st::text where key = 'admin_step' and value::bigint < st;
  return found;
end $$;

-- ---------------------------------------------------------------------------------------------------------------
--  Utilidades
-- ---------------------------------------------------------------------------------------------------------------
create or replace function rnx.cfg(p_key text) returns text language sql stable set search_path = '' as $$
  select value from rnx.config where key = p_key
$$;

create or replace function rnx.token_ok(p_token text) returns boolean language sql immutable set search_path = '' as $$
  select p_token is not null and p_token ~ '^[0-9a-f]{64}$'
$$;

create or replace function rnx.user_of(p_token text) returns rnx.users language sql stable set search_path = '' as $$
  select * from rnx.users where rnx.token_ok(p_token) and token_hash = sha256(convert_to(p_token, 'UTF8'))
$$;

create or replace function rnx.machine_of(p_machine text) returns bytea language sql immutable set search_path = '' as $$
  select case when p_machine ~ '^[0-9a-f]{64}$' then sha256(convert_to(p_machine, 'UTF8')) end
$$;

-- Dado de baja por un admin (el PC o cualquier otra clave del mismo PC)
create or replace function rnx.banned(p_user bigint, p_machine bytea) returns boolean language sql stable set search_path = '' as $$
  select exists (select 1 from rnx.users u where not u.active and u.revoked_by = 'admin'
                 and (u.id = p_user or (p_machine is not null and u.machine = p_machine)))
$$;

create or replace function rnx.log_admin(p_admin bigint, p_action text, p_target text default null) returns void
language sql set search_path = '' as $$
  insert into rnx.audit (admin_id, action, target) values (p_admin, p_action, p_target)
$$;

-- Usuario con la sesion de admin abierta, o null
create or replace function rnx.admin_id(p_token text) returns bigint language sql stable set search_path = '' as $$
  select id from rnx.users where rnx.token_ok(p_token) and token_hash = sha256(convert_to(p_token, 'UTF8'))
    and active and is_admin and admin_on
$$;

-- Los dados de baja no pueden usar nada que pida la clave del PC (P2P incluido)
create or replace function rnx.auth(p_token text) returns bigint language plpgsql set search_path = '' as $$
declare v bigint;
begin
  if not rnx.token_ok(p_token) then return null; end if;
  select id into v from rnx.users where token_hash = sha256(convert_to(p_token, 'UTF8')) and active;
  update rnx.users set last_seen = now() where id = v and last_seen < now() - interval '1 hour';
  return v;
end $$;

-- Estado que recibe la app (activacion, estado y entrar como admin devuelven lo mismo)
create or replace function rnx.state_of(p_user bigint) returns jsonb language sql stable set search_path = '' as $$
  select jsonb_build_object('ok', true, 'active', u.active, 'reason', u.revoked_by, 'name', u.name,
    'admin', u.is_admin and u.admin_on, 'can_admin', u.is_admin, 'beta', u.beta, 'no_p2p', u.no_p2p,
    'offline_days', rnx.cfg('offline_days')::int, 'min_version', rnx.cfg('min_version'),
    'notice', (select jsonb_build_object('id', n.id, 'text', n.text, 'level', n.level) from rnx.notices n
               where n.active and (n.expires_at is null or n.expires_at > now()) order by n.id desc limit 1))
  from rnx.users u where u.id = p_user
$$;

-- ---------------------------------------------------------------------------------------------------------------
--  App: activar, estado, entrar como admin, enviar log
-- ---------------------------------------------------------------------------------------------------------------
create or replace function rnx.activate(p_token text, p_code text, p_machine text, p_version text, p_pc text)
returns jsonb language plpgsql security definer set search_path = '' as $$
declare
  v_ip text := coalesce(host(rnx.client_ip()), '-');
  c text := upper(regexp_replace(coalesce(p_code, ''), '[\s-]', '', 'g'));
  m bytea := rnx.machine_of(p_machine);
  u rnx.users := rnx.user_of(p_token);
  kind text; inv rnx.invites; v bigint;
begin
  if not rnx.token_ok(p_token) then return rnx.fail('bad_token'); end if;
  if rnx.too_many('activate', v_ip, 10, interval '10 minutes') then return rnx.fail('rate'); end if;
  if rnx.secret('rnx_code') is null then return rnx.fail('not_configured'); end if;

  if c ~ '^[0-9]{6}$' then
    kind := case when rnx.admin_code_ok(c) then 'admin' when rnx.code_step('rnx_code', c) is not null then 'code' end;
  elsif c ~ '^[A-Z0-9]{8}$' then
    select * into inv from rnx.invites where code = c and not revoked and used_at is null and expires_at > now() for update;
    if inv.id is not null then kind := 'invite'; end if;
  end if;
  if kind is null then
    insert into rnx.attempts (kind, who) values ('activate', v_ip);
    return rnx.fail('wrong');
  end if;
  if kind <> 'admin' and rnx.banned(u.id, m) then return rnx.fail('revoked'); end if;

  if u.id is null then
    insert into rnx.users (token_hash, activated_at, machine, version, pc, last_seen)
      values (sha256(convert_to(p_token, 'UTF8')), now(), m, left(p_version, 20), left(p_pc, 80), now()) returning id into v;
  else
    v := u.id;
    update rnx.users set active = true, revoked_at = null, revoked_by = null, activated_at = coalesce(activated_at, now()),
      machine = coalesce(m, machine), version = left(p_version, 20), pc = left(p_pc, 80), last_seen = now() where id = v;
  end if;
  if kind = 'admin' then
    update rnx.users set is_admin = true, admin_on = true where id = v;
    perform rnx.log_admin(v, 'admin_login');
  elsif kind = 'invite' then
    update rnx.invites set used_by = v, used_at = now() where id = inv.id;
  end if;
  return rnx.state_of(v) || jsonb_build_object('via', kind);
end $$;

-- Al arrancar y cada 30 minutos. p_proof solo lo mandan los PCs que ya estaban activados antes de la 5.8.0:
-- HMAC-SHA256 de su clave con el secreto antiguo, que demuestra que pasaron la activacion de entonces.
create or replace function rnx.status(p_token text, p_machine text, p_version text, p_pc text, p_proof text)
returns jsonb language plpgsql security definer set search_path = '' as $$
declare u rnx.users := rnx.user_of(p_token); m bytea := rnx.machine_of(p_machine); s text; v bigint;
begin
  if not rnx.token_ok(p_token) then return rnx.fail('bad_token'); end if;
  if u.id is null or u.activated_at is null then
    s := rnx.secret('rnx_migrate');
    if s is null or p_proof is null or now() > rnx.cfg('migrate_until')::timestamptz or rnx.banned(u.id, m)
       or p_proof <> encode(extensions.hmac(convert_to(p_token, 'UTF8'), rnx.b32(s), 'sha256'), 'hex') then
      return jsonb_build_object('ok', true, 'active', false, 'reason', 'unknown');
    end if;
    if u.id is null then
      insert into rnx.users (token_hash, activated_at) values (sha256(convert_to(p_token, 'UTF8')), now()) returning id into v;
    else
      v := u.id;
      update rnx.users set activated_at = now() where id = v;
    end if;
  else
    v := u.id;
  end if;
  update rnx.users set last_seen = now(), machine = coalesce(m, machine), version = left(p_version, 20), pc = left(p_pc, 80)
    where id = v and active;
  return rnx.state_of(v);
end $$;

-- Un PC ya activado entra como admin con el codigo de admin
create or replace function rnx.admin_login(p_token text, p_code text) returns jsonb
language plpgsql security definer set search_path = '' as $$
declare v_ip text := coalesce(host(rnx.client_ip()), '-'); u rnx.users := rnx.user_of(p_token);
begin
  if u.id is null or not u.active then return rnx.fail('no_user'); end if;
  if rnx.too_many('admin', v_ip, 5, interval '10 minutes') then return rnx.fail('rate'); end if;
  if not rnx.admin_code_ok(regexp_replace(coalesce(p_code, ''), '\s', '', 'g')) then
    insert into rnx.attempts (kind, who) values ('admin', v_ip);
    return rnx.fail('wrong');
  end if;
  update rnx.users set is_admin = true, admin_on = true where id = u.id;
  perform rnx.log_admin(u.id, 'admin_login');
  return rnx.state_of(u.id);
end $$;

-- Abrir o cerrar la sesion de admin. Abrirla sin codigo solo vale a quien otro admin hizo admin.
create or replace function rnx.admin_session(p_token text, p_on boolean) returns jsonb
language plpgsql security definer set search_path = '' as $$
declare u rnx.users := rnx.user_of(p_token);
begin
  if u.id is null or not u.active then return rnx.fail('no_user'); end if;
  if p_on and not u.is_admin then return rnx.fail('not_admin'); end if;
  update rnx.users set admin_on = p_on where id = u.id;
  return rnx.state_of(u.id);
end $$;

create or replace function rnx.send_log(p_token text, p_message text, p_version text, p_body text) returns jsonb
language plpgsql security definer set search_path = '' as $$
declare v bigint := rnx.auth(p_token);
begin
  if v is null then return rnx.fail('no_user'); end if;
  if p_body is null or octet_length(p_body) = 0 then return rnx.fail('empty'); end if;
  if octet_length(p_body) > 1048576 then return rnx.fail('too_big'); end if;
  if rnx.too_many('log', v::text, 5, interval '1 day') then return rnx.fail('rate'); end if;
  insert into rnx.attempts (kind, who) values ('log', v::text);
  insert into rnx.logs (user_id, message, version, body) values (v, left(p_message, 500), left(p_version, 20), p_body);
  return jsonb_build_object('ok', true);
end $$;

-- ---------------------------------------------------------------------------------------------------------------
--  Panel de admin
-- ---------------------------------------------------------------------------------------------------------------
create or replace function rnx.admin_overview(p_token text) returns jsonb
language plpgsql security definer set search_path = '' as $$
declare a bigint := rnx.admin_id(p_token);
begin
  if a is null then return rnx.fail('not_admin'); end if;
  return jsonb_build_object('ok', true, 'me', a,
    'users', coalesce((select jsonb_agg(jsonb_build_object('id', u.id, 'name', u.name, 'pc', u.pc, 'version', u.version,
        'activated', u.activated_at, 'seen', u.last_seen, 'active', u.active, 'reason', u.revoked_by, 'admin', u.is_admin,
        'beta', u.beta, 'no_p2p', u.no_p2p) order by u.active desc, u.last_seen desc)
      from rnx.users u where u.activated_at is not null), '[]'::jsonb),
    'invites', coalesce((select jsonb_agg(jsonb_build_object('id', i.id, 'code', i.code, 'note', i.note, 'created', i.created_at,
        'expires', i.expires_at, 'used_by', (select name from rnx.users where id = i.used_by), 'used', i.used_at, 'revoked', i.revoked)
        order by i.id desc) from (select * from rnx.invites order by id desc limit 50) i), '[]'::jsonb),
    'notice', (select jsonb_build_object('id', n.id, 'text', n.text, 'level', n.level, 'created', n.created_at, 'expires', n.expires_at)
               from rnx.notices n where n.active and (n.expires_at is null or n.expires_at > now()) order by n.id desc limit 1),
    'rooms', coalesce((select jsonb_agg(jsonb_build_object('id', r.id, 'num', r.num, 'name', r.name, 'owner', o.name, 'expires', r.expires_at,
        'members', (select jsonb_agg(u.name order by m.host) from rnx.members m join rnx.users u on u.id = m.user_id where m.room_id = r.id))
        order by r.num) from rnx.rooms r join rnx.users o on o.id = r.owner_id where r.expires_at > now()), '[]'::jsonb),
    'logs', coalesce((select jsonb_agg(jsonb_build_object('id', l.id, 'user', u.name, 'message', l.message, 'version', l.version,
        'at', l.created_at, 'seen', l.seen, 'size', octet_length(l.body)) order by l.id desc)
      from rnx.logs l left join rnx.users u on u.id = l.user_id), '[]'::jsonb),
    'audit', coalesce((select jsonb_agg(jsonb_build_object('at', x.at, 'admin', u.name, 'action', x.action, 'target', x.target) order by x.id desc)
      from (select * from rnx.audit order by id desc limit 300) x left join rnx.users u on u.id = x.admin_id), '[]'::jsonb),
    'config', (select jsonb_object_agg(key, value) from rnx.config where key in ('min_version', 'offline_days')));
end $$;

-- p_field: active | admin | beta | p2p
create or replace function rnx.admin_user(p_token text, p_user bigint, p_field text, p_value boolean) returns jsonb
language plpgsql security definer set search_path = '' as $$
declare a bigint := rnx.admin_id(p_token); t text;
begin
  if a is null then return rnx.fail('not_admin'); end if;
  select coalesce(name, '#' || id) into t from rnx.users where id = p_user;
  if t is null then return rnx.fail('no_user'); end if;
  if p_user = a and p_field in ('active', 'admin') then return rnx.fail('self'); end if;
  case p_field
    when 'active' then
      if p_value then
        update rnx.users set active = true, revoked_at = null, revoked_by = null, last_seen = now() where id = p_user;
      else
        update rnx.users set active = false, revoked_at = now(), revoked_by = 'admin', admin_on = false where id = p_user;
        delete from rnx.rooms where owner_id = p_user;
        delete from rnx.members where user_id = p_user;
      end if;
    when 'admin' then
      update rnx.users set is_admin = p_value, admin_on = p_value and admin_on where id = p_user;
    when 'beta' then
      update rnx.users set beta = p_value where id = p_user;
    when 'p2p' then
      update rnx.users set no_p2p = not p_value where id = p_user;
      if not p_value then
        delete from rnx.rooms where owner_id = p_user;
        delete from rnx.members where user_id = p_user;
      end if;
    else return rnx.fail('bad_field');
  end case;
  perform rnx.log_admin(a, p_field || ':' || case when p_value then 'on' else 'off' end, t);
  return jsonb_build_object('ok', true);
end $$;

create or replace function rnx.admin_invite(p_token text, p_days int, p_note text) returns jsonb
language plpgsql security definer set search_path = '' as $$
declare a bigint := rnx.admin_id(p_token); al text := 'ABCDEFGHJKLMNPQRSTUVWXYZ23456789'; c text; b bytea;
begin
  if a is null then return rnx.fail('not_admin'); end if;
  if p_days not in (1, 7, 30) then return rnx.fail('bad_days'); end if;
  loop
    b := extensions.gen_random_bytes(8); c := '';
    for i in 0 .. 7 loop c := c || substr(al, (get_byte(b, i) % 32) + 1, 1); end loop;
    exit when not exists (select 1 from rnx.invites where code = c);
  end loop;
  insert into rnx.invites (code, note, created_by, expires_at) values (c, nullif(left(btrim(p_note), 80), ''), a, now() + make_interval(days => p_days));
  perform rnx.log_admin(a, 'invite_create', c || ' (' || p_days || ')');
  return jsonb_build_object('ok', true, 'code', c);
end $$;

create or replace function rnx.admin_invite_revoke(p_token text, p_id bigint) returns jsonb
language plpgsql security definer set search_path = '' as $$
declare a bigint := rnx.admin_id(p_token); c text;
begin
  if a is null then return rnx.fail('not_admin'); end if;
  update rnx.invites set revoked = true where id = p_id and used_at is null returning code into c;
  if c is null then return rnx.fail('no_invite'); end if;
  perform rnx.log_admin(a, 'invite_revoke', c);
  return jsonb_build_object('ok', true);
end $$;

-- Publica un aviso (sustituye al anterior). p_text vacio = quitar el aviso. p_hours null = hasta que se quite.
create or replace function rnx.admin_notice(p_token text, p_text text, p_level text, p_hours int) returns jsonb
language plpgsql security definer set search_path = '' as $$
declare a bigint := rnx.admin_id(p_token); t text := btrim(coalesce(p_text, ''));
begin
  if a is null then return rnx.fail('not_admin'); end if;
  if char_length(t) > 300 or (t <> '' and p_level not in ('info', 'important')) then return rnx.fail('bad_notice'); end if;
  update rnx.notices set active = false where active;
  if t <> '' then
    insert into rnx.notices (text, level, created_by, expires_at)
      values (t, p_level, a, case when p_hours > 0 then now() + make_interval(hours => p_hours) end);
  end if;
  perform rnx.log_admin(a, case when t = '' then 'notice_clear' else 'notice_set' end, nullif(left(t, 80), ''));
  return jsonb_build_object('ok', true);
end $$;

create or replace function rnx.admin_room_close(p_token text, p_room uuid) returns jsonb
language plpgsql security definer set search_path = '' as $$
declare a bigint := rnx.admin_id(p_token); n text;
begin
  if a is null then return rnx.fail('not_admin'); end if;
  delete from rnx.members where room_id = p_room;
  delete from rnx.rooms where id = p_room returning '#' || num || ' ' || name into n;
  if n is null then return rnx.fail('no_room'); end if;
  perform rnx.log_admin(a, 'room_close', n);
  return jsonb_build_object('ok', true);
end $$;

create or replace function rnx.admin_log(p_token text, p_id bigint) returns jsonb
language plpgsql security definer set search_path = '' as $$
declare a bigint := rnx.admin_id(p_token); b text;
begin
  if a is null then return rnx.fail('not_admin'); end if;
  update rnx.logs set seen = true where id = p_id returning body into b;
  if b is null then return rnx.fail('no_log'); end if;
  return jsonb_build_object('ok', true, 'body', b);
end $$;

create or replace function rnx.admin_config(p_token text, p_key text, p_value text) returns jsonb
language plpgsql security definer set search_path = '' as $$
declare a bigint := rnx.admin_id(p_token);
begin
  if a is null then return rnx.fail('not_admin'); end if;
  if not ((p_key = 'min_version' and (p_value = '' or p_value ~ '^[0-9]{1,3}\.[0-9]{1,3}\.[0-9]{1,3}$'))
       or (p_key = 'offline_days' and p_value in ('3', '7', '14', '30'))) then return rnx.fail('bad_value'); end if;
  update rnx.config set value = p_value where key = p_key;
  perform rnx.log_admin(a, 'config:' || p_key, nullif(p_value, ''));
  return jsonb_build_object('ok', true);
end $$;

-- Nuevo codigo general: el anterior deja de activar PCs nuevos. Devuelve la direccion otpauth para el QR.
create or replace function rnx.admin_rotate(p_token text) returns jsonb
language plpgsql security definer set search_path = '' as $$
declare a bigint := rnx.admin_id(p_token); s text := rnx.b32enc(extensions.gen_random_bytes(20)); sid uuid;
begin
  if a is null then return rnx.fail('not_admin'); end if;
  select id into sid from vault.secrets where name = 'rnx_code';
  if sid is null then return rnx.fail('not_configured'); end if;
  perform vault.update_secret(sid, s);
  perform rnx.log_admin(a, 'code_rotate');
  return jsonb_build_object('ok', true, 'uri',
    'otpauth://totp/RNX%20Cache%20Cleaner?secret=' || s || '&issuer=RNX%20Cache%20Cleaner&algorithm=SHA1&digits=6&period=30');
end $$;

-- ---------------------------------------------------------------------------------------------------------------
--  P2P: los usuarios sin P2P no pueden crear, entrar ni seguir en salas
-- ---------------------------------------------------------------------------------------------------------------
do $$
declare f text; d text; n int;
begin
  foreach f in array array['create_room', 'join_room', 'sync', 'list_rooms'] loop
    d := pg_get_functiondef(('rnx.' || f)::regproc);
    n := (length(d) - length(replace(d, 'if v is null then return rnx.fail(''no_user''); end if;', ''))) / length('if v is null then return rnx.fail(''no_user''); end if;');
    if n <> 1 then raise exception 'rnx.%: % coincidencias', f, n; end if;
    execute replace(d, 'if v is null then return rnx.fail(''no_user''); end if;',
      'if v is null then return rnx.fail(''no_user''); end if;
  if exists (select 1 from rnx.users where id = v and no_p2p) then return rnx.fail(''banned''); end if;');
  end loop;
end $$;

-- ---------------------------------------------------------------------------------------------------------------
--  Limpieza (pg_cron cada 10 minutos): bajas por no conectarse, logs viejos
-- ---------------------------------------------------------------------------------------------------------------
create or replace function rnx.cleanup() returns void language sql set search_path = '' as $$
  delete from rnx.rooms where expires_at <= now();
  delete from rnx.members where last_seen < now() - interval '10 minutes';
  delete from rnx.attempts where at < now() - interval '1 day';
  delete from rnx.logs where created_at < now() - interval '30 days';
  update rnx.users set active = false, revoked_at = now(), revoked_by = 'idle', admin_on = false
    where active and activated_at is not null and not is_admin
      and last_seen < now() - make_interval(days => rnx.cfg('offline_days')::int);
$$;

-- ---------------------------------------------------------------------------------------------------------------
--  Acceso: solo las funciones public.* se llaman desde la app
-- ---------------------------------------------------------------------------------------------------------------
revoke all on function rnx.b32(text), rnx.b32enc(bytea), rnx.totp(bytea, bigint), rnx.secret(text), rnx.code_step(text, text),
  rnx.admin_code_ok(text), rnx.cfg(text), rnx.token_ok(text), rnx.user_of(text), rnx.machine_of(text), rnx.banned(bigint, bytea),
  rnx.log_admin(bigint, text, text), rnx.admin_id(text), rnx.state_of(bigint), rnx.cleanup() from public, anon, authenticated;

create or replace function public.rnx_activate(p_token text, p_code text, p_machine text, p_version text, p_pc text) returns jsonb
  language sql set search_path = '' as $$ select rnx.activate(p_token, p_code, p_machine, p_version, p_pc) $$;
create or replace function public.rnx_status(p_token text, p_machine text, p_version text, p_pc text, p_proof text) returns jsonb
  language sql set search_path = '' as $$ select rnx.status(p_token, p_machine, p_version, p_pc, p_proof) $$;
create or replace function public.rnx_admin_login(p_token text, p_code text) returns jsonb
  language sql set search_path = '' as $$ select rnx.admin_login(p_token, p_code) $$;
create or replace function public.rnx_admin_session(p_token text, p_on boolean) returns jsonb
  language sql set search_path = '' as $$ select rnx.admin_session(p_token, p_on) $$;
create or replace function public.rnx_send_log(p_token text, p_message text, p_version text, p_body text) returns jsonb
  language sql set search_path = '' as $$ select rnx.send_log(p_token, p_message, p_version, p_body) $$;
create or replace function public.rnx_admin_overview(p_token text) returns jsonb
  language sql set search_path = '' as $$ select rnx.admin_overview(p_token) $$;
create or replace function public.rnx_admin_user(p_token text, p_user bigint, p_field text, p_value boolean) returns jsonb
  language sql set search_path = '' as $$ select rnx.admin_user(p_token, p_user, p_field, p_value) $$;
create or replace function public.rnx_admin_invite(p_token text, p_days int, p_note text) returns jsonb
  language sql set search_path = '' as $$ select rnx.admin_invite(p_token, p_days, p_note) $$;
create or replace function public.rnx_admin_invite_revoke(p_token text, p_id bigint) returns jsonb
  language sql set search_path = '' as $$ select rnx.admin_invite_revoke(p_token, p_id) $$;
create or replace function public.rnx_admin_notice(p_token text, p_text text, p_level text, p_hours int) returns jsonb
  language sql set search_path = '' as $$ select rnx.admin_notice(p_token, p_text, p_level, p_hours) $$;
create or replace function public.rnx_admin_room_close(p_token text, p_room uuid) returns jsonb
  language sql set search_path = '' as $$ select rnx.admin_room_close(p_token, p_room) $$;
create or replace function public.rnx_admin_log(p_token text, p_id bigint) returns jsonb
  language sql set search_path = '' as $$ select rnx.admin_log(p_token, p_id) $$;
create or replace function public.rnx_admin_config(p_token text, p_key text, p_value text) returns jsonb
  language sql set search_path = '' as $$ select rnx.admin_config(p_token, p_key, p_value) $$;
create or replace function public.rnx_admin_rotate(p_token text) returns jsonb
  language sql set search_path = '' as $$ select rnx.admin_rotate(p_token) $$;
