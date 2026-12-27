# PokeBank

Banco e editor de saves de Pokémon, num app só, para PC, iPhone e Android. Junta ideias do [PKForge](https://github.com/sofianeelhor/PKForge), do [OpenHome](https://github.com/andrewbenington/OpenHome) e do [PKSM](https://github.com/FlagBrew/PKSM), com o motor do [PKHeX](https://github.com/kwsch/PKHeX).

- **Abre saves** dos jogos principais, do Red/Blue ao Legends Z-A, de emulador ou de console desbloqueado.
- **Banco único** para Pokémon de todas as gerações.
- **Move entre jogos** em qualquer direção, mostrando antes o que muda. Os dados originais ficam guardados e voltam quando o Pokémon retorna.
- **Edita, legaliza e cria** a partir de um texto do Showdown.
- **Aperfeiçoa em um toque:** natureza, habilidade, item, golpes, IVs e EVs de um conjunto do Smogon, sempre legal no jogo.
- **Eventos, mochila, treinador, edição em lote e Pokédex viva.**
- **Sincroniza com o [FullDex](https://github.com/mamesj/fulldex):** jogue no PC, no portátil ou no celular com o mesmo save.
- **Funciona offline.** Tudo roda no seu aparelho; a sincronização é opcional.

## Usar

| Onde | Como |
| --- | --- |
| PC | Abra o site no Chrome ou Edge e clique em instalar. Só esses dois gravam direto no arquivo do emulador. |
| iPhone | Abra o site no Safari, toque em Compartilhar e em **Adicionar à Tela de Início**. Não expira. |
| Windows | Baixe o PokeBank-Windows, extraia a pasta e abra `PokeBank.exe`, ou use o site. |
| Android | Instale o APK, ou use o site. |
| iPhone, por IPA | Instale o IPA com SideStore ou AltStore. Com Apple ID grátis ele **expira em 7 dias** e precisa ser renovado. O site não tem esse limite. |

Os dados do site, do programa de Windows, do APK e do IPA são separados. A sincronização junta todos.

## Colocar no ar

1. No GitHub, abra **Settings → Pages** e em **Source** escolha **GitHub Actions**.
2. Em **Actions → Site (PWA)**, clique em **Run workflow**. O site fica em <https://pedroluccs.github.io/pokebank/> e se atualiza sozinho a cada push na `main`.

O programa de Windows, o APK e o IPA de cada versão ficam em **Actions → Apps (APK e IPA)**, no fim da página da execução. Ao criar uma tag como `v0.1.0`, o APK e o IPA também vão para **Releases**.

### Sincronizar com o Supabase

1. Crie um projeto grátis em [supabase.com](https://supabase.com).
2. No **SQL Editor**, cole [`supabase/schema.sql`](supabase/schema.sql) e clique em **Run**.
3. Em **Authentication → URL Configuration**, coloque o endereço do site em **Site URL**.
4. No PokeBank, em **Ajustes**, cole o endereço do projeto e a chave **publishable** (ou anon). Nunca use a chave secreta.
5. Crie sua conta ali mesmo. Repita só o passo 4 e entre com ela nos outros aparelhos.
6. Depois, desligue novos cadastros em **Authentication → Sign In / Providers**.

Se os dois aparelhos mudarem o mesmo save sem conexão, vale a mudança mais recente. A outra versão vai para os backups do save. Projetos grátis do Supabase pausam depois de uma semana sem uso; basta reativar no painel.

### Jogar no FullDex

O [FullDex](https://github.com/mamesj/fulldex) roda os jogos de GBA, DS e 3DS no PC, no ROG Ally, no Steam Deck, no Android, no iPhone e no Switch desbloqueado. Ligado ao PokeBank, o mesmo save acompanha você em todos eles, e o que você muda no PokeBank aparece no jogo.

1. Deixe a sincronização com o Supabase funcionando (acima).
2. No painel do Supabase, abra **Edge Functions → Deploy a new function → Via Editor**. Dê o nome **fulldex**, apague o exemplo, cole [`supabase/functions/fulldex/index.ts`](supabase/functions/fulldex/index.ts) e publique.
3. Nas configurações dessa função, desligue **Verify JWT**. O FullDex entra com uma senha própria, que a função confere.
4. No PokeBank, em **Ajustes → FullDex**, clique em **Baixar cloud.ini**.
5. Com o FullDex fechado, coloque o arquivo na pasta `settings` dele, e repita em cada aparelho. Ele contém a sua senha: não compartilhe.

O FullDex busca o save ao abrir o jogo e envia depois que você salva. Os de 3DS sincronizam em **Hub → Cloud Saves → Sync All Now**. Feche o jogo antes de mexer no save pelo PokeBank. Se os dois lados mudarem, os dois apps perguntam qual vale e guardam o outro nos backups. ROM hacks com formato próprio continuam sincronizando entre os FullDex, mas não abrem no PokeBank.

### Backup no Google Drive

Só funciona no site, porque o Google bloqueia login dentro de apps.

1. No [Google Cloud](https://console.cloud.google.com), crie um projeto e ative a **Google Drive API**.
2. Configure a tela de consentimento e adicione seu e-mail como usuário de teste.
3. Crie um **ID do cliente OAuth** do tipo **Aplicativo da Web**, com `https://pedroluccs.github.io` em **Origens JavaScript autorizadas**.
4. Cole o ID em **Ajustes**.

### Assinar o APK

Sem uma chave fixa, cada APK novo exige desinstalar o anterior, o que apaga os dados dele. Para evitar isso, crie uma chave (precisa do Java):

```
keytool -genkeypair -keystore pokebank.keystore -alias pokebank -keyalg RSA -keysize 4096 -validity 10000
```

Em **Settings → Secrets and variables → Actions**, crie `ANDROID_KEYSTORE_BASE64` (o arquivo em base64) e `ANDROID_KEYSTORE_PASSWORD`. Guarde o arquivo em lugar seguro e não o envie ao repositório.

## Onde fica o save

- **DeSmuME no PC:** o arquivo `.dsv` da pasta `Battery`.
- **Manic EMU no iPhone:** segure o dedo no jogo e escolha exportar ou importar save. Pelo app Arquivos, os saves de DS ficam em `3DS/sdmc/saves/nds`.
- **Outros emuladores no PC:** o arquivo `.sav` ou `.srm` (GBA, DS), ou o arquivo `main` da pasta de saves do jogo (3DS e Switch). Feche o jogo antes de abrir e de gravar.
- **Switch:** exige console desbloqueado. Copie o save com JKSV ou Checkpoint, edite o `main` (ou `SaveData.bin`, no BDSP) e restaure. O Switch 2 não tem acesso aos saves hoje; a compatibilidade vale para os mesmos arquivos vindos de outro lugar.
- **3DS e DS:** Checkpoint, TWiLight Menu++ ou o arquivo do flashcard.

### DS entre o PC e o iPhone

O DeSmuME guarda o save com um rodapé de 122 bytes, e apaga um `.dsv` que chega sem ele. O Manic EMU usa o mesmo conteúdo no núcleo DeSmuME. O PokeBank preserva esse rodapé ao gravar e o cria quando falta, então o mesmo save vai e volta:

1. Abra o `.dsv` (ou o `.srm` do Manic EMU) no PokeBank. Com a sincronização ligada, ele aparece no outro aparelho.
2. Toque em **Exportar** e escolha **DeSmuME e Manic EMU**. O nome do arquivo tem que ser igual ao da ROM.
3. Coloque na pasta `Battery` ou importe no Manic EMU, sempre com o jogo fechado.

Save states (`.dst`, `.ds1`) não servem: salve pelo menu do próprio jogo.

Faça uma cópia do save antes. O PokeBank também guarda backups no aparelho.

## Limites

- **ROM hacks não abrem** (Unbound, Radical Red e outras). O formato é diferente e gravar estragaria o save.
- Levar um Pokémon para uma geração anterior funciona no jogo, mas ele será apontado como ilegal lá.
- Não leve Pokémon editados para o Pokémon HOME, batalhas online ou trocas com outras pessoas. A conta ou o console podem ser banidos.

## Desenvolver

Precisa do [.NET SDK 10](https://dotnet.microsoft.com/download).

```
dotnet test tests/PokeBank.Tests
dotnet run --project src/PokeBank.Web
```

| Pasta | Conteúdo |
| --- | --- |
| `src/PokeBank.Engine` | Saves, transferência, legalização, edição |
| `src/PokeBank.UI` | Telas, dados locais e sincronização |
| `src/PokeBank.Web` | Site instalável (PWA) |
| `src/PokeBank.App` | Android e iOS |
| `vendor/PKHeX.Core.AutoMod` | Auto Legality Mod |

Para testar com saves de verdade, aponte `POKEBANK_SAVES` para uma pasta. Não envie saves ao repositório.

## Licença e créditos

[GPLv3](LICENSE), a mesma do PKHeX. Usa PKHeX.Core (kwsch e colaboradores), [Auto Legality Mod](https://github.com/santacrab2/PKHeX-Plugins) (MIT) e código de conversão adaptado do PKForge. As imagens dos Pokémon vêm do [PokeAPI](https://github.com/PokeAPI/sprites), do PKHeX e do [Pokémon Showdown](https://pokemonshowdown.com) e não fazem parte deste repositório.

Os conjuntos do botão Aperfeiçoar são do [Smogon](https://www.smogon.com/dex/) e de quem os escreve. O app os baixa de [data.pkmn.cc](https://data.pkmn.cc) quando você usa o botão; eles não ficam neste repositório.

O visual segue o do [PKForge](https://github.com/sofianeelhor/PKForge) (GPLv3), criado por spritedmistery sobre o do PKSM. Os ícones em `src/PokeBank.UI/wwwroot/ui` vêm dele. A fonte NDS12 é de [Caveras](http://fontstruct.com/fontstructors/caveras), sob [CC BY-NC-SA 3.0](http://creativecommons.org/licenses/by-nc-sa/3.0/): **não pode ser usada comercialmente**, ao contrário do resto do projeto.

Projeto de fã, sem ligação com Nintendo, Creatures, Game Freak ou The Pokémon Company.
