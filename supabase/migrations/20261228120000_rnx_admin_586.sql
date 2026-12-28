-- 5.8.6 (administracion):
--  * descartar un log enviado (por ejemplo, cuando ya se ha descargado)
--  * dias sin conexion a mano: de 1 a 365
--  * invitaciones con varios usos (de 1 a 100); cada persona cuenta una vez y se guarda quien la uso
--  * el panel ensena tambien las cuentas sin migrar (de antes de la 5.8.0)
--  * avisos "hasta la version X": dejan de verse al actualizar a X (se filtra en el servidor, tambien para versiones viejas)

-- ---- Version como numeros para comparar: '5.8.10' -> {5,8,10}. null si no se entiende
create or replace function rnx.ver(p text) returns int[] language sql immutable set search_path = '' as $$
  select array[m[1]::int, m[2]::int, coalesce(m[3], '0')::int]
  from regexp_match(coalesce(p, ''), '^\s*v?(\d{1,4})\.(\d{1,4})(?:\.(\d{1,4}))?') m where m is not null
$$;
revoke all on function rnx.ver(text) from public, anon, authenticated;

-- ---- Logs: descartar
create or replace function rnx.admin_log_delete(p_token text, p_id bigint) returns jsonb
language plpgsql security definer set search_path = '' as $$
declare a bigint := rnx.admin_id(p_token); who text;
begin
  if a is null then return rnx.fail('not_admin'); end if;
  select u.name into who from rnx.logs l left join rnx.users u on u.id = l.user_id where l.id = p_id;
  delete from rnx.logs where id = p_id;
  if not found then return rnx.fail('no_log'); end if;
  perform rnx.log_admin(a, 'log_delete', coalesce(who, '?') || ' #' || p_id);
  return jsonb_build_object('ok', true);
end $$;

create or replace function public.rnx_admin_log_delete(p_token text, p_id bigint) returns jsonb
  language sql set search_path = '' as $$ select rnx.admin_log_delete(p_token, p_id) $$;

-- ---- Ajustes: dias sin conexion de 1 a 365
create or replace function rnx.admin_config(p_token text, p_key text, p_value text) returns jsonb
language plpgsql security definer set search_path = '' as $$
declare a bigint := rnx.admin_id(p_token);
begin
  if a is null then return rnx.fail('not_admin'); end if;
  if not ((p_key = 'min_version' and (p_value = '' or p_value ~ '^[0-9]{1,3}\.[0-9]{1,3}\.[0-9]{1,3}$'))
       or (p_key = 'offline_days' and p_value ~ '^[0-9]{1,3}$' and p_value::int between 1 and 365)) then return rnx.fail('bad_value'); end if;
  update rnx.config set value = p_value where key = p_key;
  perform rnx.log_admin(a, 'config:' || p_key, nullif(p_value, ''));
  return jsonb_build_object('ok', true);
end $$;

-- ---- Invitaciones con varios usos
alter table rnx.invites add column if not exists max_uses int not null default 1 check (max_uses between 1 and 100);
alter table rnx.invites add column if not exists uses int not null default 0;
update rnx.invites set uses = 1 where used_at is not null and uses = 0;

create table if not exists rnx.invite_uses (
  invite_id bigint not null references rnx.invites (id) on delete cascade,
  user_id bigint not null references rnx.users (id) on delete cascade,
  at timestamptz not null default now(),
  primary key (invite_id, user_id)
);
alter table rnx.invite_uses enable row level security;
insert into rnx.invite_uses (invite_id, user_id, at)
  select id, used_by, used_at from rnx.invites where used_by is not null and used_at is not null on conflict do nothing;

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
    select * into inv from rnx.invites where code = c and not revoked and uses < max_uses and expires_at > now() for update;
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
    -- Cada persona cuenta una vez: si vuelve a activar con la misma invitacion, no gasta otro uso
    if not exists (select 1 from rnx.invite_uses where invite_id = inv.id and user_id = v) then
      insert into rnx.invite_uses (invite_id, user_id) values (inv.id, v);
      update rnx.invites set uses = uses + 1, used_by = v, used_at = now() where id = inv.id;
    end if;
  end if;
  return rnx.state_of(v) || jsonb_build_object('via', kind);
end $$;

create or replace function rnx.admin_invite(p_token text, p_days int, p_note text, p_uses int) returns jsonb
language plpgsql security definer set search_path = '' as $$
declare a bigint := rnx.admin_id(p_token); al text := 'ABCDEFGHJKLMNPQRSTUVWXYZ23456789'; c text; b bytea;
begin
  if a is null then return rnx.fail('not_admin'); end if;
  if p_days not in (1, 7, 30) then return rnx.fail('bad_days'); end if;
  if p_uses is null or p_uses not between 1 and 100 then return rnx.fail('bad_uses'); end if;
  loop
    b := extensions.gen_random_bytes(8); c := '';
    for i in 0 .. 7 loop c := c || substr(al, (get_byte(b, i) % 32) + 1, 1); end loop;
    exit when not exists (select 1 from rnx.invites where code = c);
  end loop;
  insert into rnx.invites (code, note, created_by, expires_at, max_uses)
    values (c, nullif(left(btrim(p_note), 80), ''), a, now() + make_interval(days => p_days), p_uses);
  perform rnx.log_admin(a, 'invite_create', c || ' (' || p_days || 'd, ' || p_uses || 'x)');
  return jsonb_build_object('ok', true, 'code', c);
end $$;

-- La de antes (3 datos) sigue valiendo para una sola persona
create or replace function rnx.admin_invite(p_token text, p_days int, p_note text) returns jsonb
  language sql security definer set search_path = '' as $$ select rnx.admin_invite(p_token, p_days, p_note, 1) $$;

create or replace function public.rnx_admin_invite(p_token text, p_days int, p_note text, p_uses int) returns jsonb
  language sql set search_path = '' as $$ select rnx.admin_invite(p_token, p_days, p_note, p_uses) $$;

-- Anular: mientras le queden usos
create or replace function rnx.admin_invite_revoke(p_token text, p_id bigint) returns jsonb
language plpgsql security definer set search_path = '' as $$
declare a bigint := rnx.admin_id(p_token); c text;
begin
  if a is null then return rnx.fail('not_admin'); end if;
  update rnx.invites set revoked = true where id = p_id and not revoked and uses < max_uses returning code into c;
  if c is null then return rnx.fail('no_invite'); end if;
  perform rnx.log_admin(a, 'invite_revoke', c);
  return jsonb_build_object('ok', true);
end $$;

-- ---- Avisos hasta una version
alter table rnx.notices add column if not exists until_version text;

create or replace function rnx.admin_notice(p_token text, p_text text, p_level text, p_hours int, p_until text) returns jsonb
language plpgsql security definer set search_path = '' as $$
declare a bigint := rnx.admin_id(p_token); t text := btrim(coalesce(p_text, '')); un text := nullif(btrim(coalesce(p_until, '')), '');
begin
  if a is null then return rnx.fail('not_admin'); end if;
  if char_length(t) > 300 or (t <> '' and p_level not in ('info', 'important')) then return rnx.fail('bad_notice'); end if;
  if un is not null and un !~ '^[0-9]{1,3}\.[0-9]{1,3}\.[0-9]{1,3}$' then return rnx.fail('bad_version'); end if;
  update rnx.notices set active = false where active;
  if t <> '' then
    insert into rnx.notices (text, level, created_by, expires_at, until_version)
      values (t, p_level, a, case when p_hours > 0 then now() + make_interval(hours => p_hours) end, un);
  end if;
  perform rnx.log_admin(a, case when t = '' then 'notice_clear' else 'notice_set' end,
                        nullif(left(t, 80) || coalesce(' (< ' || un || ')', ''), ''));
  return jsonb_build_object('ok', true);
end $$;

create or replace function rnx.admin_notice(p_token text, p_text text, p_level text, p_hours int) returns jsonb
  language sql security definer set search_path = '' as $$ select rnx.admin_notice(p_token, p_text, p_level, p_hours, null) $$;

create or replace function public.rnx_admin_notice(p_token text, p_text text, p_level text, p_hours int, p_until text) returns jsonb
  language sql set search_path = '' as $$ select rnx.admin_notice(p_token, p_text, p_level, p_hours, p_until) $$;

create or replace function rnx.state_of(p_user bigint) returns jsonb language sql stable set search_path = '' as $$
  select jsonb_build_object('ok', true, 'active', u.active, 'reason', u.revoked_by, 'name', u.name,
    'admin', u.is_admin and u.admin_on, 'can_admin', u.is_admin, 'beta', u.beta, 'no_p2p', u.no_p2p,
    'offline_days', rnx.cfg('offline_days')::int, 'min_version', rnx.cfg('min_version'),
    'notice', (select jsonb_build_object('id', n.id, 'text', n.text, 'level', n.level) from rnx.notices n
               where n.active and (n.expires_at is null or n.expires_at > now())
                 -- "hasta la version X": solo lo ven los que tienen una version anterior a X
                 and (n.until_version is null or rnx.ver(u.version) is null or rnx.ver(u.version) < rnx.ver(n.until_version))
               order by n.id desc limit 1))
  from rnx.users u where u.id = p_user
$$;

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
        'expires', i.expires_at, 'used_by', (select name from rnx.users where id = i.used_by), 'used', i.used_at, 'revoked', i.revoked,
        'uses', i.uses, 'max_uses', i.max_uses,
        'names', (select jsonb_agg(u.name order by x.at) from rnx.invite_uses x join rnx.users u on u.id = x.user_id where x.invite_id = i.id))
        order by i.id desc) from (select * from rnx.invites order by id desc limit 50) i), '[]'::jsonb),
    'notice', (select jsonb_build_object('id', n.id, 'text', n.text, 'level', n.level, 'created', n.created_at, 'expires', n.expires_at, 'until', n.until_version)
               from rnx.notices n where n.active and (n.expires_at is null or n.expires_at > now()) order by n.id desc limit 1),
    'rooms', coalesce((select jsonb_agg(jsonb_build_object('id', r.id, 'num', r.num, 'name', r.name, 'owner', o.name, 'expires', r.expires_at,
        'members', (select jsonb_agg(u.name order by m.host) from rnx.members m join rnx.users u on u.id = m.user_id where m.room_id = r.id))
        order by r.num) from rnx.rooms r join rnx.users o on o.id = r.owner_id where r.expires_at > now()), '[]'::jsonb),
    'logs', coalesce((select jsonb_agg(jsonb_build_object('id', l.id, 'user', u.name, 'message', l.message, 'version', l.version,
        'at', l.created_at, 'seen', l.seen, 'size', octet_length(l.body)) order by l.id desc)
      from rnx.logs l left join rnx.users u on u.id = l.user_id), '[]'::jsonb),
    'audit', coalesce((select jsonb_agg(jsonb_build_object('at', x.at, 'admin', u.name, 'action', x.action, 'target', x.target) order by x.id desc)
      from (select * from rnx.audit order by id desc limit 300) x left join rnx.users u on u.id = x.admin_id), '[]'::jsonb),
    -- Cuentas de antes de la 5.8.0 que aun no han abierto una version nueva (se registran solas al hacerlo)
    'pending', coalesce((select jsonb_agg(jsonb_build_object('id', u.id, 'name', u.name, 'created', u.created_at, 'seen', u.last_seen, 'version', u.version)
        order by u.last_seen desc nulls last) from rnx.users u where u.activated_at is null), '[]'::jsonb),
    'config', (select jsonb_object_agg(key, value) from rnx.config where key in ('min_version', 'offline_days')));
end $$;
