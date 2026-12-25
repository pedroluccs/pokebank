-- PokeBank: cole no SQL Editor do seu projeto Supabase e clique em Run. Pode rodar de novo sem perder dados.

create table if not exists public.records (
  user_id    uuid        not null default auth.uid() references auth.users on delete cascade,
  id         text        not null,
  data       text        not null default '',
  updated_at bigint      not null,
  deleted    boolean     not null default false,
  server_at  timestamptz not null default clock_timestamp(),
  primary key (user_id, id)
);

create index if not exists records_pull on public.records (user_id, server_at, id);

-- Cada pessoa só enxerga e altera as próprias linhas.
alter table public.records enable row level security;

drop policy if exists "own records" on public.records;
create policy "own records" on public.records for all to authenticated
  using ((select auth.uid()) = user_id)
  with check ((select auth.uid()) = user_id);

revoke all on public.records from anon;
grant select, insert, update on public.records to authenticated;
grant select, insert, update on public.records to service_role; -- a função do FullDex

-- A versão mais nova vence, mesmo que um aparelho envie uma antiga depois.
create or replace function public.records_newest_wins() returns trigger
language plpgsql set search_path = '' as $$
begin
  if tg_op = 'UPDATE' and new.updated_at < old.updated_at then
    return null;
  end if;
  new.server_at := clock_timestamp();
  return new;
end $$;

drop trigger if exists records_newest_wins on public.records;
create trigger records_newest_wins before insert or update on public.records
  for each row execute function public.records_newest_wins();
