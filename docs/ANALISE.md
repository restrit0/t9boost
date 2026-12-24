# Análise do PC

Analisar só lê. Nada é alterado até você confirmar.

## O que cada modo verifica

| Modo | Cobertura |
| --- | --- |
| Completa (**Analisar meu PC**) | Todas as categorias. Pastas pessoais, pastas autorizadas e discos que não são o do Windows para arquivos sem uso e duplicados; todos os discos fixos para arquivos grandes e resíduos de desenvolvimento |
| Rápida | Temporários, arquivos sem uso nas pastas autorizadas, programas, inicialização, memória e saúde |
| Personalizada | As categorias, pastas, discos e período escolhidos |

## Classificação

| Situação | Significado |
| --- | --- |
| Seguro para limpar | Descartável por definição, conforme as [regras de limpeza](REGRAS-DE-LIMPEZA.md). Só estes itens podem vir marcados |
| Revisar | Precisa da sua decisão: arquivos seus, programas, dependências e inicialização |
| Protegido | Aparece para explicar o espaço ocupado, mas não pode ser marcado |

Um arquivo aparece em uma categoria só, nesta ordem: duplicados, sem uso, grandes. O espaço recuperável soma temporários, arquivos sem uso, resíduos e as cópias excedentes. Programas e o que pode ser transferido são mostrados à parte.

## Resíduos de desenvolvimento

| Pasta | Exige ao lado |
| --- | --- |
| `node_modules`, `.next`, `.nuxt`, `.svelte-kit`, `.turbo`, `.parcel-cache` | `package.json` |
| `.angular` | `angular.json` |
| `target` | `Cargo.toml`, e `CACHEDIR.TAG` dentro da pasta |

- Um projeto com arquivo ou atividade do Git nos últimos 30 dias fica protegido.
- São recusadas pastas do sistema, de aplicativos, de jogos, em nuvem, protegidas por você ou alcançadas por links, e pastas de programas instalados.
- Antes de apagar, tudo é conferido de novo. A pasta é renomeada primeiro: se algum arquivo estiver em uso, nada muda.
- Links dentro da pasta são removidos sem tocar no destino.
- Volumes do Docker e distribuições do WSL não são alcançados.

## Programas

A última abertura vem do registro que o próprio Windows mantém para o menu Iniciar. Ele não cobre todos os programas; quando não há registro, a página diz isso.

| Situação | Critério |
| --- | --- |
| Em uso | Aberto agora ou inicia com o Windows |
| Usado com frequência, ocasional | Aberto há menos de 30 dias, ou de 30 a 90 |
| Pouco utilizado | Sem abertura registrada há 90 dias |
| Possivelmente abandonado | Sem abertura registrada há 180 dias |
| Essencial | Componentes, drivers, anticheats e segurança. Não pode ser marcado |

## Inicialização

O T9Boost usa a mesma marca de "desativado" do Gerenciador de Tarefas e guarda o valor original. Itens de todos os usuários são ajustados nas Configurações do Windows.
