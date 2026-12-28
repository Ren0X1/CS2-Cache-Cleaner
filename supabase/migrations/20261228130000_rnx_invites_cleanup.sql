-- Las invitaciones caducadas o anuladas se borran solas a las 24 horas (las gastadas del todo se quedan como registro)
alter table rnx.invites add column if not exists revoked_at timestamptz;
update rnx.invites set revoked_at = now() where revoked and revoked_at is null;

create or replace function rnx.admin_invite_revoke(p_token text, p_id bigint) returns jsonb
language plpgsql security definer set search_path = '' as $$
declare a bigint := rnx.admin_id(p_token); c text;
begin
  if a is null then return rnx.fail('not_admin'); end if;
  update rnx.invites set revoked = true, revoked_at = now() where id = p_id and not revoked and uses < max_uses returning code into c;
  if c is null then return rnx.fail('no_invite'); end if;
  perform rnx.log_admin(a, 'invite_revoke', c);
  return jsonb_build_object('ok', true);
end $$;

create or replace function rnx.cleanup() returns void language sql set search_path = '' as $$
  delete from rnx.rooms where expires_at <= now();
  delete from rnx.members where last_seen < now() - interval '10 minutes';
  delete from rnx.attempts where at < now() - interval '1 day';
  delete from rnx.logs where created_at < now() - interval '30 days';
  delete from rnx.invites where uses < max_uses
    and ((revoked and coalesce(revoked_at, created_at) < now() - interval '24 hours') or expires_at < now() - interval '24 hours');
  update rnx.users set active = false, revoked_at = now(), revoked_by = 'idle', admin_on = false
    where active and activated_at is not null and not is_admin
      and last_seen < now() - make_interval(days => rnx.cfg('offline_days')::int);
$$;
