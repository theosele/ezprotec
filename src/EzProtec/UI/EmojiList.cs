namespace EzProtec.UI;

/// <summary>
/// Os emojis da tabela, com as palavras da busca. Só entram os que o Windows 10 já tem; bandeiras de países ficam de
/// fora porque a fonte do Windows as mostra como letras.
/// </summary>
internal static class EmojiList
{
    public sealed record Item(string Text, string Words);
    public sealed record Category(string Name, string Icon, Item[] Items);

    private static Category[]? _all;
    public static Category[] All => _all ??=
    [
        Read("Carinhas e pessoas", "😀", Faces),
        Read("Animais e natureza", "🐻", Nature),
        Read("Comidas e bebidas", "🍔", Food),
        Read("Atividades", "⚽", Activities),
        Read("Viagens e lugares", "🚗", Travel),
        Read("Objetos", "💡", Objects),
        Read("Símbolos", "💛", Symbols),
    ];

    private static Category Read(string name, string icon, string list) => new(name, icon,
        [.. list.Split('|', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).Select(entry =>
        {
            var space = entry.IndexOf(' ');
            var text = entry[..space];
            // Os símbolos antigos só ficam coloridos com este seletor.
            return new Item(EmojiText.IsEmoji(text) ? text : text + "\uFE0F", entry[(space + 1)..]);
        })]);

    private const string Faces = """
        😀 sorriso feliz|😃 sorriso feliz olhos|😄 sorriso alegre|😁 sorriso dentes|😆 risada|😅 riso suor alívio nervoso|🤣 rolando de rir gargalhada|😂 chorando de rir risada kkk|
        🙂 sorriso leve|🙃 de cabeça para baixo ironia|😉 piscadinha piscar|😊 sorriso corado feliz|😇 anjo santo|🥰 apaixonado corações amor|😍 olhos de coração apaixonado amor|🤩 estrelas encantado uau|
        😘 beijo coração|😗 beijo|😚 beijo corado|😙 beijo sorriso|😋 delícia gostoso língua|😛 língua|😜 língua piscando brincadeira|🤪 maluco doido|😝 língua olhos fechados|🤑 dinheiro rico|
        🤗 abraço|🤭 risinho mão na boca ops|🤫 silêncio segredo quieto|🤔 pensando dúvida hmm|🤐 boca fechada zíper segredo|🤨 desconfiado sobrancelha|😐 neutro sério|😑 sem expressão|😶 sem boca mudo|
        😏 malicioso sorrisinho|😒 chateado tédio|🙄 revirando os olhos|😬 careta tenso|🤥 mentira pinóquio|😌 aliviado calmo|😔 triste pensativo|😪 sono cansado|🤤 babando|😴 dormindo sono zzz|
        😷 máscara doente|🤒 febre doente termômetro|🤕 machucado cabeça curativo|🤢 enjoo nojo|🤮 vômito enjoo|🤧 espirro gripe|🥵 calor quente|🥶 frio congelando|🥴 tonto bêbado|😵 tonto zonzo|🤯 cabeça explodindo surpreso|
        🤠 caubói chapéu|🥳 festa aniversário comemorar|😎 óculos escuros legal|🤓 nerd óculos|🧐 monóculo analisar|😕 confuso|😟 preocupado|🙁 triste|☹ muito triste|😮 surpreso boca aberta|😯 surpreso|😲 chocado espantado|
        😳 envergonhado vergonha|🥺 por favor olhinhos pidão|😦 espantado|😧 angustiado|😨 medo assustado|😰 ansioso suor|😥 triste aliviado|😢 choro triste lágrima|😭 chorando muito choro|😱 grito susto medo|
        😖 frustrado|😣 sofrendo|😞 decepcionado|😓 suor cansado|😩 exausto cansado|😫 cansado|🥱 bocejo sono tédio|😤 bufando orgulho raiva|😡 raiva bravo|😠 bravo irritado|🤬 xingando palavrão raiva|
        😈 diabinho|👿 diabo bravo|💀 caveira morto|☠ caveira ossos perigo|💩 cocô|🤡 palhaço|👻 fantasma|👽 alienígena et|👾 monstro jogo|🤖 robô|😺 gato feliz|😹 gato rindo|😻 gato apaixonado|😿 gato chorando|🙈 macaco não vejo vergonha|🙉 macaco não ouço|🙊 macaco não falo|
        👋 tchau oi aceno|🤚 mão levantada|🖐 mão aberta cinco|✋ mão pare|🖖 vulcano|👌 ok perfeito|🤏 pouquinho|✌ paz vitória|🤞 dedos cruzados sorte torcer|🤟 te amo|🤘 rock|🤙 hang loose liga|👈 esquerda apontar|👉 direita apontar|👆 cima apontar|👇 baixo apontar|☝ um dedo atenção|
        👍 joinha positivo legal ok sim|👎 negativo não ruim|✊ punho força|👊 soco toca aqui|🤛 soco esquerda|🤜 soco direita|👏 palmas aplausos parabéns|🙌 mãos para cima aleluia comemorar|👐 mãos abertas|🤲 mãos juntas|🤝 aperto de mão acordo fechado|🙏 obrigado por favor rezar amém|✍ escrevendo|💅 unha esmalte|🤳 selfie|💪 força músculo braço|
        👂 orelha ouvir|👃 nariz|🧠 cérebro inteligente|👀 olhos olhando|👁 olho|👅 língua|👄 boca|👶 bebê|👦 menino|👧 menina|👨 homem|👩 mulher|👴 idoso avô|👵 idosa avó|
        🤦 mão no rosto aff|🤦‍♂️ homem mão no rosto aff|🤦‍♀️ mulher mão no rosto aff|🤷 dar de ombros não sei|🤷‍♂️ homem dar de ombros não sei|🤷‍♀️ mulher dar de ombros não sei|🙋 mão levantada eu|🙋‍♂️ homem mão levantada eu|🙋‍♀️ mulher mão levantada eu|🙅 não proibido|🙆 ok tudo bem|🙇 reverência desculpa|
        👨‍💻 programador computador trabalho|👩‍💻 programadora computador trabalho|👨‍💼 executivo escritório trabalho|👩‍💼 executiva escritório trabalho|👨‍🔧 mecânico técnico|👩‍🔧 mecânica técnica|👨‍⚖️ juiz|👩‍⚖️ juíza|👨‍🏫 professor|👩‍🏫 professora|👨‍⚕️ médico|👩‍⚕️ médica|👮 polícia|🕵 detetive|👷 obra construção|🎅 papai noel natal|🤶 mamãe noel natal|
        🚶 andando|🏃 correndo pressa|💃 dançando dança|🕺 dançando homem dança|👫 casal|👪 família|👨‍👩‍👧 família filha|🗣 falando|👤 pessoa|👥 pessoas grupo|👣 pegadas|💋 beijo batom
        """;

    private const string Nature = """
        🐶 cachorro|🐱 gato|🐭 rato|🐹 hamster|🐰 coelho páscoa|🦊 raposa|🐻 urso|🐼 panda|🐨 coala|🐯 tigre|🦁 leão|🐮 vaca|🐷 porco|🐸 sapo|🐵 macaco|🐔 galinha|🐧 pinguim|🐦 pássaro|🐤 pintinho|🦆 pato|🦅 águia|🦉 coruja|🦇 morcego|🐺 lobo|🐴 cavalo|🦄 unicórnio|
        🐝 abelha|🐛 lagarta bug inseto|🦋 borboleta|🐌 caracol lento|🐞 joaninha|🐜 formiga|🕷 aranha|🦂 escorpião|🦟 mosquito|🐢 tartaruga lento|🐍 cobra|🦎 lagarto|🦖 dinossauro|🐙 polvo|🦐 camarão|🦀 caranguejo|🐟 peixe|🐬 golfinho|🐳 baleia|🦈 tubarão|🐊 jacaré|🐘 elefante|🦒 girafa|🐪 camelo|🐑 ovelha|🐐 cabra|🦥 preguiça|🐾 patas|
        🌵 cacto|🎄 árvore de natal|🌲 pinheiro árvore|🌳 árvore|🌴 palmeira praia|🌱 broto muda|🌿 erva folha|🍀 trevo sorte|🍁 folha outono|🍂 folhas secas|🍃 folhas vento|💐 buquê flores|🌷 tulipa flor|🌹 rosa flor|🥀 rosa murcha|🌺 flor hibisco|🌸 flor cerejeira|🌼 flor|🌻 girassol flor|
        🌞 sol rosto|🌝 lua cheia rosto|🌚 lua nova rosto|🌙 lua noite|🌎 terra mundo américa|💫 estrelas tontura|⭐ estrela|🌟 estrela brilhante|✨ brilho brilhos|⚡ raio energia|☄ cometa|💥 explosão|🔥 fogo quente|🌪 tornado|🌈 arco-íris|☀ sol|⛅ sol nuvem|☁ nuvem|🌧 chuva|⛈ tempestade|❄ neve frio|⛄ boneco de neve|💨 vento rápido|💧 gota água|💦 suor água|☔ guarda-chuva chuva|🌊 onda mar
        """;

    private const string Food = """
        🍎 maçã|🍐 pera|🍊 laranja tangerina|🍋 limão|🍌 banana|🍉 melancia|🍇 uva|🍓 morango|🍒 cereja|🍑 pêssego|🥭 manga|🍍 abacaxi|🥥 coco|🥝 kiwi|🍅 tomate|🍆 berinjela|🥑 abacate|🥦 brócolis|🥬 alface folha|🥒 pepino|🌶 pimenta|🌽 milho|🥕 cenoura|🧄 alho|🧅 cebola|🥔 batata|🥜 amendoim|
        🍞 pão|🥐 croissant|🥖 pão baguete|🧀 queijo|🥚 ovo|🍳 ovo frito cozinhar|🥞 panqueca|🧇 waffle|🥓 bacon|🥩 carne churrasco|🍗 frango coxa|🍖 carne osso|🌭 cachorro-quente|🍔 hambúrguer lanche|🍟 batata frita|🍕 pizza|🥪 sanduíche|🌮 taco|🥗 salada|🍝 macarrão espaguete|🍜 sopa lámen|🍲 panela comida|🍛 arroz curry|🍣 sushi|🍚 arroz|🍿 pipoca|
        🍦 sorvete casquinha|🍨 sorvete|🍩 rosquinha donut|🍪 biscoito bolacha|🎂 bolo aniversário|🍰 bolo fatia|🧁 cupcake|🥧 torta|🍫 chocolate|🍬 bala doce|🍭 pirulito|🍮 pudim|🍯 mel|
        🥛 leite|☕ café|🍵 chá|🧃 suco caixinha|🥤 refrigerante copo|🍺 cerveja|🍻 cerveja brinde|🥂 brinde espumante|🍷 vinho|🥃 uísque|🍸 drinque|🍹 drinque tropical|🍾 champanhe comemorar|🧉 chimarrão mate|🧊 gelo|🍴 talheres almoço|🍽 prato talheres almoço jantar
        """;

    private const string Activities = """
        ⚽ futebol bola|🏀 basquete bola|🏈 futebol americano|⚾ beisebol|🎾 tênis|🏐 vôlei|🎱 sinuca|🏓 ping-pong|🏸 badminton|🥅 gol|🏹 arco flecha|🎣 pesca|🥊 boxe luva|🥋 judô karatê|🛹 skate|🏋 academia peso|🚴 bicicleta ciclismo|🏊 natação|🏄 surfe|🧘 yoga meditação|
        🏆 troféu campeão|🥇 ouro primeiro medalha|🥈 prata segundo medalha|🥉 bronze terceiro medalha|🏅 medalha|🎖 medalha militar|🎗 laço|🎫 ingresso|🎟 ingresso entrada|🎪 circo|🎭 teatro|🎨 arte pintura|🎬 cinema claquete|🎤 microfone cantar|🎧 fone música|🎼 partitura|🎹 piano teclado|🥁 bateria tambor|🎷 saxofone|🎺 trompete|🎸 guitarra violão|🎻 violino|
        🎲 dado jogo|♟ xadrez|🎯 alvo meta|🎳 boliche|🎮 videogame jogo controle|🎰 caça-níquel|🧩 quebra-cabeça|🎉 festa confete parabéns|🎊 festa confete|🎈 balão festa|🎁 presente|🎀 laço|🎃 abóbora halloween|🎆 fogos ano novo|🎇 fogos estrelinha|🧨 bombinha
        """;

    private const string Travel = """
        🚗 carro|🚕 táxi|🚙 carro suv|🚌 ônibus|🏎 carro corrida|🚓 polícia viatura|🚑 ambulância|🚒 bombeiro|🚐 van|🚚 caminhão entrega|🚛 caminhão carreta|🚜 trator|🛵 moto scooter|🏍 moto|🚲 bicicleta|🛴 patinete|🚨 sirene alerta|🚂 trem|🚇 metrô|✈ avião viagem|🛫 avião decolagem|🛬 avião pouso|🚀 foguete lançamento|🛸 disco voador|🚁 helicóptero|⛵ barco vela|🚢 navio|⚓ âncora|⛽ gasolina posto|🚧 obra em construção|🚦 semáforo|🛑 pare|🗺 mapa|
        🗽 estátua da liberdade|🗼 torre|🏰 castelo|🏟 estádio|🎡 roda gigante|🎢 montanha-russa|⛲ fonte|🏖 praia|🏝 ilha|🌋 vulcão|⛰ montanha|🏕 acampamento|⛺ barraca|🏠 casa|🏡 casa jardim|🏢 prédio escritório|🏣 correio|🏥 hospital|🏦 banco|🏨 hotel|🏪 loja|🏫 escola|🏭 fábrica|🏛 cartório tribunal prédio público|⛪ igreja|🌅 nascer do sol|🌃 noite cidade|🌉 ponte noite
        """;

    private const string Objects = """
        ⌚ relógio|📱 celular telefone|💻 notebook computador|⌨ teclado|🖥 computador monitor|🖨 impressora imprimir|🖱 mouse|💾 disquete salvar|💿 cd|📷 câmera foto|📸 foto flash|📹 filmadora vídeo|🎥 câmera cinema|📞 telefone|☎ telefone|📺 televisão tv|📻 rádio|🎙 microfone|⏱ cronômetro|⏰ despertador alarme hora|⌛ ampulheta tempo|⏳ ampulheta aguarde esperando|📡 antena|🔋 bateria|🔌 tomada|💡 ideia lâmpada|🔦 lanterna|🕯 vela|🗑 lixeira lixo|
        💸 dinheiro voando gasto|💵 dinheiro nota|💰 dinheiro saco|💳 cartão|💎 diamante|⚖ balança justiça|🔧 chave ferramenta conserto|🔨 martelo|🛠 ferramentas manutenção|⛏ picareta|🔩 parafuso|⚙ engrenagem configuração|🧱 tijolo|🧲 ímã|💣 bomba|🔪 faca|🛡 escudo proteção|🔮 bola de cristal|🔭 telescópio|🔬 microscópio|💊 remédio|💉 vacina injeção|🧬 dna|🦠 vírus|🌡 termômetro|🧹 vassoura limpeza|🧻 papel higiênico|🚽 banheiro privada|🚿 chuveiro banho|🧼 sabão|🛎 campainha|🔑 chave|🗝 chave antiga|🚪 porta|🪑 cadeira|🛋 sofá|🛏 cama|🧸 urso pelúcia|🛒 carrinho compras|
        ✉ carta envelope|📩 mensagem recebida|📧 e-mail|💌 carta de amor|📥 entrada|📤 saída|📦 caixa pacote|🏷 etiqueta|📜 pergaminho|📄 documento página|📃 documento|📑 documento marcadores|📊 gráfico barras|📈 gráfico subindo|📉 gráfico caindo|🗒 bloco de notas|📆 calendário|📅 calendário data|📇 fichário|🗃 arquivo caixa|🗄 arquivo gaveta|📋 prancheta lista|📁 pasta|📂 pasta aberta|📰 jornal notícia|📓 caderno|📕 livro|📚 livros estudo|📖 livro aberto|🔖 marcador|🔗 link|📎 clipe anexo|📐 esquadro|📏 régua|📌 alfinete fixar|📍 local alfinete|✂ tesoura|🖊 caneta assinar|✒ caneta|📝 anotar escrever memorando|✏ lápis|🔍 lupa buscar pesquisar|🔎 lupa buscar|🔏 cadeado caneta|🔐 cadeado chave|🔒 cadeado fechado|🔓 cadeado aberto|
        👓 óculos|🕶 óculos escuros|👔 camisa gravata|👕 camiseta|👖 calça|👗 vestido|👟 tênis|👠 salto|👑 coroa rei rainha|🎩 cartola|🎓 formatura|👜 bolsa|💼 maleta trabalho|🎒 mochila|☂ guarda-chuva|💍 anel aliança casamento
        """;

    private const string Symbols = """
        ❤ coração vermelho amor|🧡 coração laranja|💛 coração amarelo|💚 coração verde|💙 coração azul|💜 coração roxo|🖤 coração preto|🤍 coração branco|🤎 coração marrom|💔 coração partido|❣ coração exclamação|💕 corações|💞 corações girando|💓 coração batendo|💗 coração crescendo|💖 coração brilhando|💘 coração flecha|💝 coração presente|
        ✅ certo feito concluído ok|☑ marcado feito|✔ certo visto|❌ errado não x|❎ x verde|❓ pergunta dúvida|❔ pergunta|❗ exclamação atenção importante|❕ exclamação|‼ exclamação dupla|⁉ exclamação pergunta|⚠ aviso atenção cuidado|⛔ proibido entrada|🚫 proibido|📵 celular proibido|🔞 dezoito|💯 cem perfeito nota|💢 raiva|♨ quente|💬 balão conversa|💭 pensamento|💤 sono dormir|🔔 sino notificação|🔕 sino silenciado|🔇 mudo som|🔈 som|🔊 som alto|📢 aviso anúncio|📣 megafone|
        🆗 ok|🆕 novo|🆙 up|🆒 cool legal|🆓 grátis|🆘 socorro ajuda|🅿 estacionamento|ℹ informação|➡ direita seta|⬅ esquerda seta|⬆ cima seta|⬇ baixo seta|↩ voltar seta|🔄 atualizar recarregar|🔃 atualizar|🔙 voltar|🔜 em breve|🔝 topo|▶ play tocar|⏸ pausa|⏹ parar|⏩ avançar|⏪ voltar rápido|🔁 repetir|🔀 aleatório|➕ mais somar|➖ menos|➗ dividir|✖ vezes multiplicar|♾ infinito|💲 cifrão dinheiro|♻ reciclar|
        1️⃣ um 1|2️⃣ dois 2|3️⃣ três 3|4️⃣ quatro 4|5️⃣ cinco 5|6️⃣ seis 6|7️⃣ sete 7|8️⃣ oito 8|9️⃣ nove 9|0️⃣ zero 0|🔟 dez 10|#️⃣ jogo da velha hashtag|🔴 vermelho círculo|🟠 laranja círculo|🟡 amarelo círculo|🟢 verde círculo|🔵 azul círculo|🟣 roxo círculo|⚫ preto círculo|⚪ branco círculo|⬛ preto quadrado|⬜ branco quadrado|♥ copas coração|♠ espadas|♦ ouros|♣ paus|✝ cruz|☮ paz|☯ yin yang|🎵 música nota|🎶 música notas|©️ copyright|®️ registrado|™ marca|🏁 bandeira chegada fim|🚩 bandeira vermelha alerta|🏳 bandeira branca|🏳️‍🌈 bandeira arco-íris lgbt
        """;
}
