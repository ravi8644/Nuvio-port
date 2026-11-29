# Nuvio Xbox — cliente UWP experimental

Este projeto é um cliente UWP separado, configurado para x64 e sideload no Xbox Dev Mode. Ele não contém o APK Android nem tenta convertê-lo.

## Recursos desta versão inicial

- Interface de TV em português do Brasil, navegável por controle/teclado.
- Interface reformulada com navegação por mouse, botões focáveis e cards amplos em formato de cartaz para filmes e séries.
- Cards de streams maiores e selecionáveis por mouse ou controle.
- Seleção de temporada/episódio para séries quando o add-on fornece vídeos ou metadados.
- Controles explícitos de reproduzir, pausar, avançar/retroceder 10 segundos e tamanho/visibilidade da legenda.
- Adição, validação, persistência e remoção de URLs de manifests Stremio.
- Importação de uma lista `.txt` com URLs de manifests e aceitação de links `stremio://` que apontem para um manifesto HTTPS.
- Consulta básica de catálogos de filmes/séries e streams por título.
- Reprodução de URLs diretas HTTP/HTTPS aceitas pelo MediaPlayer do Windows.
- Busca automática nos add-ons configurados por legendas em português, priorizando pt-BR, e sobreposição temporizada para legendas SRT/WebVTT.
- Link para o diretório comunitário de add-ons indicado pelo usuário.
- Diagnóstico que informa quais add-ons realmente declaram catálogos.
- Perfis locais, favoritos e salvamento periódico da minutagem durante a reprodução.
- Portal HTTP local na porta 8765 para enviar uma URL de manifesto do celular quando Xbox e celular estão na mesma rede.
- Pipeline GitHub Actions em Windows para compilar e assinar um APPX de teste x64.

## Limitações importantes

Isto ainda não é um port completo do NuvioMobile. O motor Nuvio de plugins WASM/QuickJS, os plugins nativos, a integração Android libmpv/Media3 e o MPVKit iOS não rodam neste UWP. O cliente inicial só entende manifests Stremio e URLs diretas que o MediaPlayer do Xbox aceite. Streams P2P/torrent, headers específicos, DRM, reprodução por libmpv, login/contas Nuvio, sincronização de perfis/progresso e legendas injetadas como faixas nativas ainda não foram portados. A sobreposição SRT/WebVTT é experimental e precisa de teste real no Xbox.

O app não instala automaticamente todos os repositórios do site comunitário: ele aceita manifests Stremio informados pelo usuário e abre o diretório para consulta. Repositórios WASM de plugins Nuvio não são equivalentes a manifests Stremio e ainda não são compatíveis com este cliente. O app tenta preferir pt-BR quando um add-on retorna essa informação, mas disponibilidade e sincronização dependem do serviço e do formato.

No site nuvioplugin.com, os itens “Plugins Nuvio Only” exigem o motor original do Nuvio e não podem ser instalados neste cliente UWP. Para este port, use a área “Stremio Addons” e obtenha o link do manifesto. Também é possível criar um arquivo `.txt`, com uma URL HTTPS de manifesto por linha, e importá-lo pelo botão “Importar lista de add-ons”. O arquivo deve ser acessível pelo seletor de arquivos do Xbox; o Device Portal não injeta arquivos diretamente no armazenamento privado do app.

Ao abrir o botão “Portal do celular”, o app mostra o endereço local do Xbox. No celular, abra `http://IP_DO_XBOX:8765`, informe a URL de um manifesto e envie. O portal apenas cadastra URLs de add-ons; ele não executa plugins nem substitui o Xbox Device Portal. O histórico e a posição são dados locais por perfil e não sincronizam com a conta original do Nuvio.

## Build no GitHub Actions

Faça push de alterações em `xbox/**` para `port/xbox-devmode` ou execute manualmente o workflow **Build Nuvio Xbox APPX**. O job Windows cria um certificado temporário, compila o cliente para x64, assina o APPX e publica o pacote e o certificado `.cer` como artefato da execução. O certificado vale somente para aquele build; confie o `.cer` correspondente no ambiente de teste conforme o fluxo do Xbox Device Portal. Não reutilize esse certificado em futuras versões.

O sucesso de compilação não comprova compatibilidade de cada codec, add-on, resolução ou legenda. O teste final precisa ser feito no Xbox Series em Dev Mode.

O player depende dos codecs e formatos suportados pelo MediaPlayer do Xbox. Se houver áudio sem imagem, o stream provavelmente usa um codec de vídeo, contêiner, DRM ou cabeçalho que o player UWP não consegue decodificar. A interface agora informa a falha e permite tentar outro stream; ela não converte codecs nem remove DRM.
