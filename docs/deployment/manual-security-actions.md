# Ações Manuais de Segurança

> Ações que o repositório não executa sozinho: rotação de credenciais, restrição da chave Firebase no console do Google, revisão do histórico Git e configuração das variáveis novas na VM.
> Execute as ações antes do próximo deploy de produção.

---

## Resumo

| # | Ação | Quando | Responsável |
|---|------|--------|-------------|
| 1 | [Rotacionar a senha do banco](#1-rotacionar-a-senha-do-banco) | Antes do próximo deploy | DevOps |
| 2 | [Restringir a Firebase Web API Key](#2-restringir-a-firebase-web-api-key) | Antes do próximo deploy | Dono do projeto Firebase |
| 3 | [Revisar o histórico Git quanto aos `.env`](#3-revisar-o-histórico-git-quanto-aos-env) | Antes de publicar ou auditar o repositório | Mantenedor |
| 4 | [Retirar a chave de `appsettings.Development.json`](#chave-em-appsettingsdevelopmentjson) | Antes do próximo deploy | Desenvolvedor |
| 5 | [Definir as variáveis novas na VM](#4-variáveis-novas-e-alteradas) | Antes do deploy | DevOps |
| 6 | [Medir a sub-rede da `caddy-network`](#medir-a-sub-rede-da-caddy-network) | Antes do deploy | DevOps |

Os valores entre `< >` são placeholders. Substitua-os pelos valores reais no gerenciador de senhas ou no `.env` da VM. Nunca grave valores reais em arquivos versionados, em documentação ou em mensagens de commit.

---

## 1. Rotacionar a senha do banco

Troque a senha do banco de produção se ela já esteve em arquivo versionado, em cópia de `.env` fora da VM ou em algum valor padrão do projeto. Mesmo sem essas situações, a troca é recomendada antes do primeiro deploy com a configuração nova.

1. Gere uma senha forte e aleatória, por exemplo com `openssl rand -base64 32`, e guarde-a no gerenciador de senhas.
2. Conecte-se ao PostgreSQL com um usuário administrador e altere a senha do usuário da aplicação:

   ```sql
   ALTER USER <POSTGRES_USER> WITH PASSWORD '<NOVA_SENHA>';
   ```

   Se o mesmo usuário for usado por outro sistema na `shared-db-network`, atualize também esse sistema.

3. Na VM, edite `/opt/l2sledger/.env` e troque o valor de `POSTGRES_PASSWORD`. O `docker-compose.prod.yml` monta a `ConnectionStrings__DefaultConnection` a partir dessa variável, então não há outro lugar para alterar.

4. Recrie o container do backend para ele ler a nova senha:

   ```bash
   cd /opt/l2sledger
   docker compose -f docker-compose.prod.yml up -d backend
   ```

5. Confirme que o backend está saudável:

   ```bash
   docker inspect --format '{{.State.Health.Status}}' l2sledger-backend
   ```

   O resultado esperado é `healthy`. Se o status for `unhealthy`, veja [9-troubleshooting.md](9-troubleshooting.md).

6. Atualize a senha local de quem usou valores reais no `.env` de desenvolvimento.

---

## 2. Restringir a Firebase Web API Key

A Web API Key do Firebase identifica o projeto. Ela não concede acesso aos dados sozinha, mas uma chave sem restrição pode ser usada por outros sites e consumir cota. Por isso a chave deve ter restrição de origem e restrição de API.

Os nomes dos campos abaixo seguem o console em português. Eles podem variar conforme o idioma da conta.

### Restrição por domínio

1. Abra o Google Cloud Console, no projeto do Firebase, em **APIs e serviços > Credenciais**.
2. Abra a chave de API usada pelo frontend.
3. Em **Restrições de aplicativo**, escolha **Sites** (referenciadores HTTP) e adicione somente:
   - `https://<HOST_PUBLICO>/*`
   - Para desenvolvimento local, `http://localhost:<PORTA_DO_VITE>/*`. A porta padrão do Vite é 5173. Evite curinga de porta em produção.

### Restrição por API

1. Em **Restrições de API**, escolha **Restringir chave**.
2. Marque somente as APIs que o app usa. Pela configuração atual do frontend, são a **Identity Toolkit API** (`identitytoolkit.googleapis.com`) e a **Token Service API** (`securetoken.googleapis.com`).
3. Salve.

> Bloquear uma API que o app usa interrompe o login. Confirme a lista antes de salvar e teste o login logo depois.

### Verificação

- Login, cadastro e renovação de sessão funcionam pelo domínio público.
- Uma página hospedada em outra origem não consegue usar a chave. O Firebase devolve erro de chave ou de referenciador bloqueado.

### Chave Firebase versionada

A chave já foi versionada, e o histórico Git guarda o valor. Por isso ela deve ser tratada como exposta: restrinja-a como descrito acima. Se preferir encerrar a chave antiga, crie uma nova chave já restrita, atualize as variáveis `FIREBASE_WEB_API_KEY` e `VITE_FIREBASE_API_KEY` na VM e exclua a chave antiga depois de confirmar o deploy.

---

## 3. Revisar o histórico Git quanto aos `.env`

Os arquivos `.env` da raiz e de `frontend/` estão no `.gitignore`. A revisão verifica se algum deles entrou em commit, em qualquer branch ou tag.

As consultas abaixo são somente leitura. Não use `git filter-repo`, `git reset --hard`, `git push --force` nem outros comandos que reescrevam o histórico durante esta revisão.

1. Atualize as referências remotas. O comando não altera arquivos locais:

   ```bash
   git fetch --all
   ```

2. Confirme que os arquivos não estão no índice atual:

   ```bash
   git ls-files -- .env frontend/.env
   ```

   A saída deve ficar vazia.

3. Procure os arquivos em todos os commits de todas as referências:

   ```bash
   git log --all --oneline -- .env frontend/.env
   git log --all --oneline -- "*.env"
   ```

   Cada comando deve ficar sem saída. Qualquer commit listado significa que o arquivo foi versionado em algum momento.

4. Se algum commit aparecer, trate todos os valores daquele arquivo como expostos:
   - rotacione a senha do banco (seção 1) e as chaves que estavam no arquivo;
   - não reescreva o histórico sem combinar com o time, porque a reescrita muda os hashes de todos os clones;
   - registre a ocorrência e a decisão no canal de segurança do projeto.

### Chave em `appsettings.Development.json`

O arquivo `backend/src/L2SLedger.API/appsettings.Development.json` está versionado e tem vários commits no histórico. Ele não é um `.env`, então a consulta acima não o encontra. Para ver os commits dele:

```bash
git log --all --oneline -- backend/src/L2SLedger.API/appsettings.Development.json
```

Retire a chave `Firebase:WebApiKey` desse arquivo, deixando um valor vazio ou um placeholder. Para o desenvolvimento local, informe a chave por variável de ambiente, por exemplo `Firebase__WebApiKey`, fora do repositório. Faça a remoção em commit próprio. A restrição da seção 2 continua sendo o controle principal.

---

## 4. Variáveis novas e alteradas

As variáveis abaixo controlam filtros de host, origens aceitas, redes de proxy confiáveis e o limite de exportações. Os valores são lidos pelo backend na inicialização.

| Variável | Finalidade | Padrão | Exemplo |
|----------|------------|--------|---------|
| `ALLOWED_HOSTS` | Hosts aceitos pelo backend (`AllowedHosts`) | Sem padrão no compose de produção. Sem a variável, o `docker compose` falha | `pos.example.com;localhost` |
| `CORS_ALLOWED_ORIGINS` | Origens aceitas pela política CORS e pelo bloqueio de `Origin` em métodos que alteram estado | Sem padrão no compose de produção | `https://pos.example.com` |
| `ForwardedHeaders__KnownNetworks__0` | Rede do proxy Caddy cujo `X-Forwarded-For` é aceito | `172.16.0.0/12` quando a configuração está ausente | `172.25.0.0/16` |
| `Exports__MaxActivePerUser` | Máximo de exportações pendentes ou em processamento por usuário. Ao atingir o limite, a API responde 429 com `EXPORT_LIMIT_EXCEEDED` | `3` | `3` |

### ALLOWED_HOSTS

- Liste o domínio público e `localhost`. O `HEALTHCHECK` do backend chama `http://localhost:8080/health`, e sem `localhost` o container fica `unhealthy`.
- Separe os hosts com `;`, não com vírgula.
- Não inclua esquema (`https://`), barra final nem porta. O ASP.NET compara só o nome do host.
- O padrão do `appsettings.json` é `*`, que aceita qualquer host. O compose de produção não usa esse padrão.

### CORS_ALLOWED_ORIGINS

- Inclua a origem pública do site com esquema e sem barra final, por exemplo `https://pos.example.com`.
- Para mais de uma origem, separe com vírgula.
- O navegador envia `Origin` também em `POST` do mesmo site. Sem a origem pública na lista, todo `POST`, `PUT`, `PATCH` e `DELETE` do site responde 403 com `AUTH_FORBIDDEN`.
- Se a variável estiver vazia, o backend usa `http://localhost:3000`. Isso bloqueia o site público, então a variável precisa estar preenchida na VM.
- Se o host público mudar, `ALLOWED_HOSTS` e `CORS_ALLOWED_ORIGINS` mudam junto.

### ForwardedHeaders__KnownNetworks__0

- Define a rede do Caddy cujo cabeçalho `X-Forwarded-For` o backend aceita. Cabeçalhos vindos de outras redes são ignorados e o IP da conexão é usado no rate limiting.
- Use a sub-rede medida na VM (seção 5). Só defina a variável se a sub-rede estiver fora de `172.16.0.0/12`.
- Quando a variável está definida, ela substitui o padrão. Para mais de uma rede, use `ForwardedHeaders__KnownNetworks__1`, e assim por diante.
- A variável precisa estar no bloco `environment` do serviço `backend` em `docker-compose.prod.yml`. Definir só no `.env` da VM não basta, porque o `.env` alimenta a interpolação do compose e não chega ao container. Esse arquivo não foi alterado nesta etapa.

### Exports__MaxActivePerUser

- Limita quantas exportações cada usuário pode ter pendentes ou em processamento. Quando o usuário já atingiu o limite, a nova solicitação recebe 429.
- Sem a variável, o backend usa `3`. Para outro valor, adicione `Exports__MaxActivePerUser=<valor>` ao bloco `environment` do serviço `backend`.

### Variáveis removidas

As variáveis `JWT_SECRET`, `JWT_ISSUER` e `JWT_AUDIENCE` (e as formas `JWT__*`) não são lidas pelo backend. Elas saíram de `.env.example`, `docker-compose.yml` e `docker-compose.prod.yml`. Remova-as também do `.env` da VM.

---

## 5. Configuração na VM antes do deploy

Execute a lista abaixo na VM, em `/opt/l2sledger`, antes de subir a nova imagem:

- [ ] `ALLOWED_HOSTS=<HOST_PUBLICO>;localhost` no `.env`
- [ ] `CORS_ALLOWED_ORIGINS=https://<HOST_PUBLICO>` no `.env`
- [ ] `POSTGRES_PASSWORD` com a senha nova (seção 1)
- [ ] Variáveis `JWT_*` removidas do `.env`
- [ ] Sub-rede da `caddy-network` medida (ver abaixo) e, se necessário, `ForwardedHeaders__KnownNetworks__0` no compose
- [ ] Permissões do `.env` mantidas em `600`: `chmod 600 /opt/l2sledger/.env`

Se `ALLOWED_HOSTS` não estiver definido, `docker compose -f docker-compose.prod.yml config` falha com a mensagem `defina ALLOWED_HOSTS`. Use esse comando para validar o arquivo antes de subir os containers.

### Medir a sub-rede da `caddy-network`

O padrão `172.16.0.0/12` cobre os pools 172.17.0.0/16 a 172.31.0.0/16 do Docker, mas não cobre redes com pool `192.168.x.x`. A sub-rede da VM precisa ser confirmada. A medição feita em uma máquina de desenvolvimento não vale para a VM.

```bash
docker network inspect caddy-network --format '{{range .IPAM.Config}}{{.Subnet}} {{end}}'
```

- Se a saída estiver dentro de `172.16.0.0/12` (do segundo octeto 16 ao 31, com primeiro octeto 172), o padrão serve e `ForwardedHeaders__KnownNetworks__0` não é necessário.
- Se estiver fora, como `192.168.x.x` ou `10.x.x.x`, defina `ForwardedHeaders__KnownNetworks__0` com essa sub-rede no bloco `environment` do backend.
- Se o Caddy roda pelo systemd, as conexões ao backend partem do gateway da `caddy-network`. O gateway faz parte da sub-rede, então a comparação com a sub-rede medida já cobre esse caso.

---

## 6. Verificação após as ações

- [ ] `docker inspect --format '{{.State.Health.Status}}' l2sledger-backend` retorna `healthy`.
- [ ] O login pelo site público funciona.
- [ ] Um `POST` com `Origin` fora de `CORS_ALLOWED_ORIGINS` responde 403 com o código `AUTH_FORBIDDEN`. Use um endpoint de escrita e a origem de teste `https://origem-de-teste.invalid`.
- [ ] Um `POST` com a origem pública responde sem 403 por causa de `Origin`.
- [ ] A chave Firebase segue funcionando depois da restrição da seção 2.

---

## 7. Acesso HTTPS ao site público (tarefa 19.7)

Estado observado por consultas somente leitura. Nenhuma configuração do Cloudflare foi alterada.

- Uma requisição direta ao IP de origem da Cloudflare, sem o cabeçalho `Host` (`http://104.21.75.28/`), recebeu HTTP 403 com o corpo `error code: 1003`. Esse código é a resposta padrão da Cloudflare para acesso direto por IP. A confirmação no painel está pendente: em **Security > Events**, verifique que não há regra de WAF customizada ou gerenciada para esse caso.
- Host público escolhido: `pos-l2sledger.lucaslima.dev.br`. Ele tem um nível abaixo do domínio, então o Universal SSL de `*.lucaslima.dev.br` cobre o nome. O host de dois níveis `pos.l2sledger.lucaslima.dev.br` não tem essa cobertura.

Ações pendentes, a cargo do responsável pela Cloudflare e pela VM:

- [ ] Criar no Cloudflare um registro DNS proxied para `pos-l2sledger.lucaslima.dev.br`, com a mesma origem do registro atual.
- [ ] Confirmar que o HTTPS do novo host responde com certificado válido.
- [ ] Na VM, em `/opt/l2sledger/.env`: `CORS_ALLOWED_ORIGINS=https://pos-l2sledger.lucaslima.dev.br` e `ALLOWED_HOSTS=pos-l2sledger.lucaslima.dev.br;localhost`.
- [ ] Atualizar o endereço do site no Caddy da VM. O Caddyfile de produção não está no repositório. O `caddy/Caddyfile.dev` do repositório usa `:80` e não tem endereço de site.

---

## Referências

- [Variáveis de Ambiente](6-environment-variables.md): referência completa das variáveis.
- [Setup de Produção](4-production-setup.md): criação do `.env` e das redes Docker.
- [Deploy em Produção](5-production-deploy.md): ordem do deploy.
- [Configuração do Caddy](7-caddy-configuration.md): proxy e cabeçalhos encaminhados.
- [Troubleshooting](9-troubleshooting.md): diagnóstico de backend `unhealthy` e de erros 403.
- [`docker-compose.prod.yml`](../../docker-compose.prod.yml): mapeamento das variáveis no container.
- [`.env.example`](../../.env.example): template de variáveis.
