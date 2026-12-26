-- Run on the independent PostgreSQL database, not the primary UNO database.
-- First obtain checkpoint_generation and checkpoint_digest from the primary DB
-- using docs/CHECKPOINT_ANCHOR_SETUP.md. Never reset an existing anchor row.
begin;
create schema if not exists uno_anchor;
create table if not exists uno_anchor.checkpoint
(
    id integer primary key check (id = 1),
    generation bigint not null check (generation >= 0),
    digest text not null check (digest ~ '^[0-9A-F]{64}$'),
    updated_at timestamptz not null default now()
);
-- Supply the exact current primary checkpoint generation and digest:
-- psql -v checkpoint_generation=... -v checkpoint_digest=...
insert into uno_anchor.checkpoint(id, generation, digest)
values (1, :'checkpoint_generation'::bigint, :'checkpoint_digest')
on conflict (id) do nothing;
commit;

-- Grant only these permissions to the dedicated anchor login (replace role name):
-- grant usage on schema uno_anchor to uno_anchor_runtime;
-- grant select, update on uno_anchor.checkpoint to uno_anchor_runtime;
