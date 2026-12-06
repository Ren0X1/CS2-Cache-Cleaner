-- RNX Cache Cleaner - https://github.com/Ren0X1/CS2-Cache-Cleaner
-- Copyright (C) Ren0X1. GPL-3.0 with the attribution terms in NOTICE.
--
-- Usernames and keep-alive. The tables live in the "rnx" schema, which the API does not expose:
-- the app can only call the public.rnx_* functions with the publishable key.

create extension if not exists pg_cron;

create schema if not exists rnx;
revoke all on schema rnx from public;

create table rnx.users (
  id          bigint generated always as identity primary key,
  name        text not null check (name ~ '^[A-Za-z0-9_.-]{3,20}$'),
  token_hash  bytea not null unique,
  created_at  timestamptz not null default now(),
  last_seen   timestamptz not null default now()
);
create unique index users_name_key on rnx.users (lower(name));

create table rnx.attempts (
  id      bigint generated always as identity primary key,
  kind    text not null,
  who     text not null,
  at      timestamptz not null default now()
);
create index attempts_idx on rnx.attempts (kind, who, at);
create index attempts_at_idx on rnx.attempts (at);

create table rnx.status (
  id    smallint primary key default 1 check (id = 1),
  value text not null
);
insert into rnx.status (value) values ('ok');

alter table rnx.users enable row level security;
alter table rnx.attempts enable row level security;
alter table rnx.status enable row level security;

create function rnx.client_ip() returns inet
language plpgsql stable set search_path = '' as $$
begin
  return (nullif(current_setting('request.headers', true), '')::json ->> 'cf-connecting-ip')::inet;
exception when others then return null;
end $$;

create function rnx.too_many(p_kind text, p_who text, p_max int, p_window interval) returns boolean
language sql stable set search_path = '' as $$
  select count(*) >= p_max from rnx.attempts
  where kind = p_kind and who = p_who and at > now() - p_window
$$;

create function rnx.auth(p_token text) returns bigint
language plpgsql volatile set search_path = '' as $$
declare v bigint;
begin
  if p_token is null or p_token !~ '^[0-9a-f]{64}$' then return null; end if;
  select id into v from rnx.users where token_hash = sha256(convert_to(p_token, 'UTF8'));
  update rnx.users set last_seen = now() where id = v and last_seen < now() - interval '1 hour';
  return v;
end $$;

create function rnx.fail(p_error text) returns jsonb
language sql immutable set search_path = '' as $$ select jsonb_build_object('ok', false, 'error', p_error) $$;

create function rnx.cleanup() returns void
language sql volatile set search_path = '' as $$
  delete from rnx.attempts where at < now() - interval '1 day';
$$;

create function rnx.register(p_token text, p_name text) returns jsonb
language plpgsql security definer set search_path = '' as $$
declare v bigint; v_ip text := coalesce(host(rnx.client_ip()), '-');
begin
  if p_token is null or p_token !~ '^[0-9a-f]{64}$' then return rnx.fail('bad_token'); end if;
  if p_name is null or p_name !~ '^[A-Za-z0-9_.-]{3,20}$' then return rnx.fail('bad_name'); end if;
  if rnx.too_many('register', v_ip, 20, interval '1 hour') then return rnx.fail('rate'); end if;
  insert into rnx.attempts (kind, who) values ('register', v_ip);
  v := rnx.auth(p_token);
  begin
    if v is null then
      insert into rnx.users (name, token_hash) values (p_name, sha256(convert_to(p_token, 'UTF8')));
    else
      update rnx.users set name = p_name, last_seen = now() where id = v;
    end if;
  exception when unique_violation then return rnx.fail('name_taken');
  end;
  return jsonb_build_object('ok', true, 'name', p_name);
end $$;

create function rnx.ping() returns text
language sql stable security definer set search_path = '' as $$ select value from rnx.status where id = 1 $$;

create function public.rnx_register(p_token text, p_name text) returns jsonb
language sql volatile security invoker set search_path = '' as $$ select rnx.register(p_token, p_name) $$;
create function public.rnx_ping() returns text
language sql stable security invoker set search_path = '' as $$ select rnx.ping() $$;

revoke execute on all functions in schema rnx from public, anon, authenticated;
revoke all on all tables in schema rnx from public, anon, authenticated;
grant usage on schema rnx to anon;
grant execute on function rnx.register(text, text), rnx.ping() to anon;
revoke execute on function public.rnx_register(text, text), public.rnx_ping() from public, authenticated;
grant execute on function public.rnx_register(text, text), public.rnx_ping() to anon;

select cron.schedule('rnx-cleanup', '*/10 * * * *', 'select rnx.cleanup()');
select cron.schedule('rnx-cron-log', '17 4 * * *', $$delete from cron.job_run_details where end_time < now() - interval '2 days'$$);
