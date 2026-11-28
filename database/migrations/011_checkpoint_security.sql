begin;
alter table uno.runtime_checkpoint add column if not exists generation bigint not null default 0 check (generation >= 0);
create or replace function uno.enforce_checkpoint_generation() returns trigger
language plpgsql set search_path = pg_catalog as $$
begin
 if new.generation <= old.generation then
  raise exception 'Checkpoint generation must advance' using errcode='23514';
 end if;
 return new;
end $$;
drop trigger if exists checkpoint_generation_guard on uno.runtime_checkpoint;
create trigger checkpoint_generation_guard before update on uno.runtime_checkpoint
for each row execute function uno.enforce_checkpoint_generation();
revoke delete, truncate, references, trigger on uno.runtime_checkpoint from uno_runtime;
revoke insert, update, delete, truncate, references, trigger on uno.cosmetic_items from uno_runtime;
revoke all on all tables in schema uno from public, anon, authenticated;
revoke create on schema uno from public, anon, authenticated, uno_runtime;
commit;
