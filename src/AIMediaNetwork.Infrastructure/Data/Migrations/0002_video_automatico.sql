-- Episódios criados com o botão "Criar vídeo": só param na aprovação do vídeo.
alter table episodes add column is_automatic boolean not null default false;
