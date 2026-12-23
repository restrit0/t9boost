# Recuperação

## Quarentena

Ao mover um arquivo para a quarentena, o T9Boost:

1. confere de novo se ele pode ser movido, se não mudou desde a análise e se há espaço;
2. registra a operação no diário;
3. move. Entre discos, copia, relê a cópia, compara o SHA-256 e só então remove o original;
4. grava um recibo ao lado do arquivo, com o caminho original.

O prazo padrão é de 30 dias. Ao fim dele, nada é excluído sem o seu comando, a menos que você ative a exclusão automática.

## O que pode ser desfeito

| Operação | Reversível |
| --- | --- |
| Quarentena | Sim, até a exclusão definitiva |
| Transferência para outro disco | Sim, enquanto o arquivo estiver no destino |
| Remoção de pasta vazia | Sim, a pasta é recriada |
| Limpeza de caches e temporários | Não. Os aplicativos os recriam |
| Esvaziar a Lixeira | Não |
| Excluir definitivamente, em Arquivos antigos ou na Quarentena | Não |

A restauração nunca sobrescreve. Se o local original estiver ocupado, o arquivo volta com outro nome.

## Depois de uma queda de energia

Na abertura seguinte, o T9Boost examina cada item que ficou pendente. Se o original existe, a cópia incompleta é descartada. Se só a cópia existe, ela é mantida e registrada. Em nenhum caso os dois são removidos.

## Se o banco de dados for perdido

Em **T9Recovery**, use **Verificar operações**. O registro é refeito a partir dos recibos guardados na pasta de quarentena.

## Limites

O T9Recovery não substitui um backup. Ele não recupera arquivos excluídos definitivamente nem protege contra defeito do disco.
