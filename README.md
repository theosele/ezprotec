# EzProtec

> **Aviso:** este é um projeto para a faculdade, feito para estudo.

Chat para a rede interna, com criptografia de ponta a ponta e janelas que não aparecem em capturas de tela.
Um único `.exe` nativo, com o .NET embutido. Não há servidor: os computadores falam direto entre si.

## Usar

1. Copie `dist\EzProtec.exe` para cada PC (Windows 10 2004 ou mais novo, 64 bits) e abra.
2. Crie um PIN de 4 a 8 números e informe seu nome. Se o Firewall do Windows perguntar, permita em **redes privadas**.
3. Quem está com o EzProtec aberto aparece em "Outras pessoas na rede". Um clique abre a conversa;
   ao enviar a primeira mensagem, a pessoa entra nos seus contatos.
4. Clique no aviso de criptografia no começo da conversa e compare o código com a pessoa, pessoalmente ou por telefone.

Fechar a janela deixa o programa perto do relógio, recebendo mensagens. Um clique no ícone abre de novo. Para encerrar: Configurações > Sair.
O programa não fica na barra de tarefas: minimizar também o esconde perto do relógio. O ícone ali ganha um ponto vermelho
quando há algo não lido, e o Windows mostra uma notificação. Notificações aparecem em capturas de tela, por isso não trazem nome
nem texto da conversa. Configurações > Configurar notificações desliga ou muda a mensagem e o ícone delas. Aparece no máximo uma a cada 30 segundos.
Mensagens para quem está off-line ficam guardadas no seu PC e seguem quando os dois estiverem abertos.

O EzProtec abre junto com o Windows, minimizado na barra de tarefas; clique nele e digite o PIN para começar a receber mensagens.
Para desligar, desmarque Configurações > Abrir com o Windows.

### PIN

O PIN é pedido sempre que o EzProtec é aberto (não ao voltar do ícone perto do relógio). Para trocar, use Configurações > Alterar PIN.
Quem esquecer só pode redefinir, e isso **apaga** histórico, contatos, grupos, arquivos e configurações deste computador.

### Grupos

Botão **+** > Novo grupo. Só quem criou muda o nome e os participantes, até 50 pessoas; qualquer um pode sair.
A foto do grupo é a mesma para todos, e qualquer participante pode trocá-la ou removê-la.
Não há servidor: cada mensagem vai direto para cada pessoa, e quem está off-line recebe quando ela e quem escreveu estiverem abertos.
Os participantes precisam alcançar uns aos outros na rede.

### Imagens e arquivos

Clique em **Anexar**, arraste para a conversa ou cole com Ctrl+V. O limite é de 200 MB por arquivo.
Imagens (JPG, PNG, GIF, BMP e WebP) de até 10 MB vindas de contatos e grupos aparecem na conversa; o resto só é baixado ao clicar em **Salvar**, com quem enviou on-line.
O arquivo salvo fica fora do EzProtec, sem criptografia.

### Comandos

Digite na conversa: `/ajuda`, `/pong`, `/uno`, `/conquistadores`, `/recorde`, `/verificar` ou `/atualizar`. Para enviar um texto que começa com barra, use `//`.

`/pong`, ou a aba **Jogos** do menu lateral, convida a pessoa para uma partida em outra janela. Mouse, setas ou W/S movem a raquete, e ganha quem fizer 7 pontos.
O recorde é a maior troca de bola com cada contato. Os dois precisam da versão 0.2.0 ou mais nova.

### UNO

`/uno` em uma conversa ou grupo cria uma partida e põe o convite ali; a aba **Jogos** também cria e mostra as abertas. De 2 a 10 pessoas entram, e quem criou começa.
A mesa é uma janela transparente que fica por cima das outras: arraste-a por qualquer lugar vazio, mude o tamanho pelas beiradas e a transparência na barra de cima ou com Ctrl+roda. Esc esconde; ela volta pelo convite ou pela aba Jogos.
Não se acumula +2 nem +4, e o +4 pode ser jogado sempre. Avise **UNO!** antes de jogar a penúltima carta ou logo depois; se alguém clicar em **Pegar** primeiro, você compra duas. Quem demora 60 segundos compra e passa; na terceira vez seguida, sai.
Teclado: setas e Enter jogam, 1 a 4 escolhem a cor, C compra, P passa, U avisa UNO e G pega.
O PC de quem criou embaralha e confere as jogadas, e manda a cada um só a própria mão. Se ele sair do jogo, os outros continuam; se fechar o EzProtec ou cair por mais de 20 segundos, a partida acaba. Quem cair tem os mesmos 20 segundos para voltar. Todos precisam desta versão ou mais nova.

### Conquistadores

A aba **Jogos**, no menu lateral, ou `/conquistadores` em qualquer conversa, abre um jogo de estratégia: comece com uma fogueira e três colonos, colete recursos,
construa e estude: a árvore de tecnologias melhora o trabalho aos poucos e leva à próxima era. Cada colono tem gostos e fica melhor no que faz. O mapa tem rios, lagos com peixes, pomares e tipos de solo, que a tecla Alt ou o botão Visualizar mostram: plantar rende mais em solo fértil, e a mina só fica em rocha. Dê profissões aos colonos na aba Colonos e eles trabalham sozinhos; marque áreas de cultivo, frutas, derrubada, pesca, mineração e guarda para dizer onde, e clique em uma para definir se é preferida, importante ou exclusiva. Eles comem: sem comida, trabalham na metade da velocidade. Por enquanto é para uma pessoa; F1 mostra os controles e Esc fecha.
Galinhas, vacas, ovelhas e bodes andam soltos em bandos que variam. Faça um cercado (Construções > Animais) e marque quem capturar em Ações: um colono atrai o animal com comida e o traz pela corda.
As pessoas pulam a cerca, os animais não; se ela abrir, eles podem fugir. Com casa e comida sobrando, casais têm filhos parecidos com os dois, que crescem gostando do que mais fizeram.
Onças vivem sozinhas, longe da vila, e não podem ser domadas. Caçam outros animais e, só com muita fome, pessoas: quem está só e longe pode morrer; em dupla, a cavalo ou de barco elas não atacam, e perto das construções só ferem e fogem. Quem corre perigo foge com um "!", menos em área exclusiva. Guardas as espantam, mas às vezes elas se irritam; caçar uma sem guardas ou arcos custa vidas.
O estoque tem limite, que cresce com depósitos. Em Ações, Limpar corta árvores de vez e Plantar árvores faz novas onde você marcar; cada área de derrubada diz se replanta sempre, só quando todas caírem ou nunca. Avisos na borda esquerda mostram o que pede atenção, e notícias na direita guardam pesquisas, nascimentos e mortes; um clique leva até lá. Há três níveis de dificuldade, escolhidos ao criar a vila; a seta (F8) recolhe a barra de baixo.
O dia dura 8 minutos, 2 deles de noite. No escuro se trabalha menos e as onças ousam mais; tochas iluminam em volta, e a fé cresce mais rápido. Às vezes a vila é atacada, sempre com aviso, ou alguém pede para morar nela. Feridas podem sangrar, e as graves precisam de cuidado logo. Um objetivo por vez aparece no canto e pode ser dispensado. A bancada faz clavas e facas de pedra, que guardas e caçadores pegam sozinhos.
O rosto na barra de cima mostra a satisfação da vila, que vem de comida, moradia, festas, fé e de um rei ou rainha: baixa, o trabalho fica lento e pode parar.

O botão direito em uma árvore, pedra, plantação ou animal abre as tarefas dali, inclusive a de fazer só aquela. A madeira só vem quando a árvore cai, e o que ninguém consegue carregar espera no chão. Mundos salvos são apagados na lixeira da aba Jogos, só neste computador.

Trocas e guerras com amigos acontecem onde os dois têm gente: mande uma expedição e clique no centro ou no acampamento do outro. A tecla **R** põe os escolhidos em combate: o botão direito ataca, saqueia ou anda,
e arrastar com ele forma uma fila. Parados, atacam só inimigos em guerra que entrem no alcance; os inimigos têm um círculo vermelho. Torres e barricadas defendem. Vila nova fica protegida por 15 minutos, e a de quem está fora do jogo não pode ser atacada.
Ao criar o mundo, escolha **Livre** ou **Um só deus**: neste, uma vila sem templos e sem defensores pode ser convertida, passa a seguir o deus de quem converteu e continua jogando; vence quem tiver todas.

Santuários e templos juntam fé, que paga milagres como apressar a colheita, curar, abençoar, lançar um raio ou reviver alguém. A religião sobe de nível e ganha nome, símbolo, profeta e doutrinas, que dificultam a vida em troca de mais fé.
Clique em uma região do mapa-múndi para escolher quem viaja e o que leva, inclusive animais. A expedição acampa perto do que foi buscar (ruínas, caça, madeira, minério ou comida), volta sozinha com a carga e não deixa assentamento; cavalos domados servem de montaria. Ao criar a vila se escolhe a seed e o tipo de mundo: normal ou com vários oceanos. Na água rasa se anda a um terço da velocidade; a funda só se cruza de barco ou ponte. Com as pesquisas certas, pontes atravessam rios e lagos, e o cais faz barcos: eles pescam no fundo e levam uma pessoa à outra margem.

Até 6 pessoas podem dividir um mundo: em **Convidar amigos**, na aba Jogos ou na aba Mundo do jogo, escolha quem está on-line. Todos precisam da mesma versão do EzProtec. Cada um funda a vila na própria região, a no máximo 3 regiões das outras, e visita os amigos mandando uma expedição.
Não há servidor: todos têm o mundo inteiro, e se o PC de quem conduz cair, outro assume em alguns segundos. Qualquer participante pode reabrir o mundo depois. A vila de quem está fora fica parada e fechada, e as visitas nela voltam para casa. Se a rede se dividir e sobrarem duas versões, vale a que juntou mais gente e, no empate, a que avançou mais; a outra fica guardada em uma cópia.
No Overlay, o fundo é sempre o print da sua própria tela, também na região dos amigos. Ele não é enviado a ninguém nem gravado em disco.

Há três modos, escolhidos na aba Jogos ou pelo teclado:

- **Overlay** (padrão, F9): ocupa a tela inteira, e o fundo é um print dela tirado ao abrir, que fica só na memória; F5 tira outro. O solo fica quase invisível.
- **Janela**: uma janela comum, com o chão de grama, areia e rocha desenhado.
- **Tela cheia** (F11): igual à janela, ocupando a tela inteira.

No Overlay, se o jogo mudar de monitor (F6 ou Win+Shift+seta), o fundo passa a ser o do monitor novo. A barra de cima tem um controle de transparência. As janelas do EzProtec não aparecem no print.
Esc minimiza o jogo, que volta pela aba **Jogos** ou pelo ícone perto do relógio. A vila é salva cifrada a cada minuto, ao minimizar e ao fechar. Sozinho, o tempo para nos dois casos; com amigos no jogo, ele continua para todos enquanto você está minimizado.

### Atualizações

O EzProtec procura versões novas neste repositório do GitHub ao abrir e a cada 6 horas, e baixa sozinho.
A troca acontece quando ele está escondido perto do relógio, sem janelas abertas; para não esperar, clique no aviso no rodapé
ou use ⋮ > Procurar atualização. Nome, contatos e conversas continuam, e o PIN não é pedido de novo nesse reinício.

⋮ > Origem das atualizações troca o repositório do GitHub usado (`dono/repositório`); vazio volta ao padrão.
O repositório precisa ter uma Release com o `EzProtec.exe`. Use só um em que você confia, porque a instalação é automática.

Em PCs sem internet, abra o `EzProtec.exe` novo com o antigo aberto e clique em **Atualizar**.

**Vindo do EzChat:** é o mesmo programa, com o nome antigo. Faça como acima: contatos e conversas são trazidos, e o `EzChat.exe` vira `EzProtec.exe`
na mesma pasta. O Windows pode pedir a permissão de rede outra vez, e atalhos para o `EzChat.exe` precisam ser refeitos.

### Navegador protegido

Configurações > Navegador protegido abre páginas em uma janela que não aparece em capturas. Usa o Edge WebView2 do próprio
Windows (já vem no 11; em alguns PCs com Windows 10 precisa ser instalado). Digite um endereço ou uma busca.
Páginas não podem usar câmera, microfone, localização nem notificações. 
Os logins podem ser tratados de dois jeitos, em Configurações > Usar navegador em modo privado:

- **Desmarcado (padrão):** os logins ficam salvos, em um arquivo cifrado com o PIN enquanto o navegador está fechado. O histórico não é guardado.
  Com ele aberto, os logins e o histórico daquele uso ficam em uma pasta comum protegida só pela conta do Windows; um programa malicioso no PC poderia lê-los.
- **Marcado:** apaga tudo o que estava salvo, e nada novo é guardado depois de fechar. Arquivos baixados continuam no PC.

Configurações > Apagar logins do navegador limpa os dados sem mudar o modo.
Diálogos do próprio Windows, como o de escolher um arquivo para enviar, não são protegidos.

### Corrigir hora

Configurações > Corrigir hora muda o relógio do Windows para 19h. Clicar de novo volta para a hora original mais o tempo que passou.
O Windows pede confirmação de administrador no primeiro uso a cada vez que o EzProtec é aberto.
Fechar o EzProtec **não** desfaz a mudança: a opção continua marcada e pode ser desfeita depois, até após reiniciar o PC.
Enquanto a hora está mudada, as mensagens enviadas e os outros programas também usam a hora alterada.

### Alguém não aparece

A busca usa UDP 48800 (broadcast) e a conversa usa TCP 48801. Se o aviso do firewall foi recusado,
rode uma vez em um PowerShell **como administrador**, ajustando o caminho:

```powershell
New-NetFirewallRule -DisplayName EzProtec -Direction Inbound -Action Allow -Program "C:\EzProtec\EzProtec.exe" -Profile Private,Domain -RemoteAddress LocalSubnet
```

Entre sub-redes ou VLANs diferentes o broadcast não passa: use **+** > Conectar por endereço IP
(e troque `LocalSubnet` pela faixa da outra rede). Wi-Fi com "isolamento de clientes" impede a conexão.

## Segurança

| Item | Como é feito |
|---|---|
| Identidade | ECDSA P-256, criada em cada PC no primeiro uso |
| Conexão | ECDH P-256 com chaves descartáveis, HKDF-SHA256, AES-256-GCM; sigilo futuro por conexão |
| Grupos | Mensagem cifrada para cada pessoa; lista de participantes assinada por quem criou |
| No disco | Histórico, contatos, configurações e arquivos em AES-256-GCM; a chave exige o PIN (PBKDF2) **e** a conta do Windows (DPAPI) |
| Atualização | HTTPS, só do repositório configurado (este, por padrão), com o SHA-256 informado pelo GitHub |
| Captura | `SetWindowDisplayAffinity(WDA_EXCLUDEFROMCAPTURE)` em toda janela, diálogo e menu; se o Windows recusar, o conteúdo é ocultado |
| Rede | Só aceita endereços privados (10.x, 172.16-31.x, 192.168.x, 169.254.x) |

O que isso **não** cobre:

- Foto da tela com o celular, ou um programa malicioso rodando no próprio PC enquanto o EzProtec está aberto.
- Um PIN curto contra quem já controla sua conta do Windows: ele pode testar as combinações. Oito números resistem bem mais que quatro.
- Os logins do navegador protegido, que ficam no formato do próprio Edge, sem o PIN.
- Antes de verificar o código, um intermediário na rede ou alguém usando o nome de um colega. Por isso a verificação importa.
- Metadados: quem observa a rede vê que dois PCs conversam, só não vê o conteúdo nem os nomes.
- O protocolo é próprio, feito com algoritmos padrão, e não passou por auditoria externa.

Em suporte remoto (AnyDesk, TeamViewer), quem acessa não vai enxergar o EzProtec. É o efeito esperado.

Os dados ficam em `%LOCALAPPDATA%\EzProtec`. Apagar essa pasta cria outra identidade, e os colegas verão um contato novo.
