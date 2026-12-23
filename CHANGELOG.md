# Mudanças

As versões seguem o [versionamento semântico](https://semver.org/lang/pt-BR/). A seção de cada versão é publicada como notas do release.

## 0.1.0-beta.3

- Armazenamento agora abre em **Liberar espaço**: mostra os temporários e caches, com o botão **Limpar agora**, e os arquivos sem uso por categoria, com acesso direto à lista para apagar.
- No mapa, cada pasta tem **Procurar arquivos sem uso** e **Mostrar no Explorador**.
- Em **Maiores arquivos**, além de transferir, é possível mover para a quarentena ou excluir definitivamente.
- A limpeza agora esvazia as pastas Temp. Antes, só saíam arquivos com mais de 3 dias, e as pastas ficavam. Permanece apenas o que está em uso ou mudou na última hora.
- Novas regras marcadas por padrão: instaladores temporários da Adobe (`C:\adobeTemp`) e de driver NVIDIA e AMD. O cache de mídia da Adobe também passa a vir marcado.
- Novas regras opcionais: cache de shaders e downloads antigos do Windows Update.
- O cache de navegadores não vem mais marcado.
- Atalho para desinstalar programas pelas Configurações do Windows.

## 0.1.0-beta.2

- Arquivos antigos agora tem **Excluir definitivamente**, que apaga do computador sem passar pela quarentena. Pede confirmação, mostra o que será apagado e avisa se houver itens selecionados escondidos por um filtro.
- Arquivos protegidos, em uso ou alterados depois da análise continuam fora do alcance da exclusão.
- Corrigido: depois de restaurar, o T9Recovery ainda mostrava os itens como se estivessem em quarentena.

O que é excluído assim não pode ser recuperado pelo T9Recovery.

## 0.1.0-beta.1

Primeira versão de teste.

Funciona nesta versão:

- Painel com saúde do PC, leituras em tempo real, componentes e jogos detectados.
- Diagnóstico que separa problemas confirmados de possíveis causas e explica cada ponto descontado.
- Limpeza de temporários, relatórios de erros e caches de navegadores e aplicativos, com simulação antes de executar.
- Busca de arquivos antigos com evidências de uso, seleção em massa, quarentena e transferência para outro disco.
- Mapa de armazenamento, maiores arquivos e duplicatas comparadas por conteúdo.
- Quarentena recuperável e T9Recovery, inclusive após uma interrupção no meio da operação.
- Páginas de memória RAM e hardware.
- Atualização pelo próprio aplicativo, com assinatura verificada e volta para a versão anterior.

Ainda não disponível:

- Otimização do Windows com um clique, Game Boost e perfis de utilização, previstos para a versão 1.0.
- Temperatura do processador, que exigiria instalar um driver de terceiros.

O instalador não tem certificado de assinatura de código. O Windows SmartScreen pode mostrar um aviso na primeira execução.
