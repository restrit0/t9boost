# CPU Boost

Monitoramento, perfis de energia, testes e orientação para o processador. O código fica em `T9Boost.Core/CpuBoost` (regras), `PowerSchemes.cs` e `ThermalSensors.cs` (Windows) e `CpuBoostService.cs` (aplicativo).

## O que cada parte usa

| Recurso | Como funciona |
| --- | --- |
| Perfis | Plano de energia do Windows, pela API documentada (`powrprof`) |
| Uso e frequência | Contadores do Windows, já usados pelo monitoramento |
| Temperatura, consumo, tensão, frequência efetiva e ventoinhas | Leitor administrativo existente (LibreHardwareMonitor com PawnIO), somente leitura |
| Limitação por energia ou corrente | Contador `% Performance Limit` do Windows, quando o firmware o informa |
| Erros de hardware | Eventos WHEA no registro do Windows |
| Undervolt, PBO, Curve Optimizer, Eco Mode da AMD, limites de energia e overclock | BIOS ou programa oficial do fabricante. O T9Boost orienta e testa, sem alterar |
| Curva das ventoinhas | BIOS ou programa da placa-mãe |

Nenhuma dependência nova foi adicionada. O que não pode ser lido aparece como "Indisponível".

## Perfis

O T9Boost duplica o plano em uso, ajusta a cópia (identificador fixo `7d9b0057-…`) e a ativa. O plano original não é alterado.

| | Turbo | Preferência por economia | Bateria |
| --- | --- | --- | --- |
| Eco | Desligado | 70 | Turbo desligado, 80 |
| Equilibrado | Eficiente | 50 | Turbo eficiente, 60 |
| Jogos | Agressivo | 10 | Como no plano original |

- Em todos, o estado mínimo é 5% e o máximo é 100%: nenhum perfil fixa a frequência máxima.
- A mudança é registrada antes de acontecer. Depois, cada valor é lido de volta; se algum não conferir, o original é religado e nada é dado como aplicado.
- A frequência com um núcleo em uso total é medida antes e depois. Se o turbo não desligar de fato no Eco, isso é dito.
- **Eco não é o Eco Mode da AMD**, que limita o consumo do processador no firmware.
- Se o usuário trocar de plano no Windows, a escolha dele prevalece e a cópia do T9Boost é removida.
- Desinstalar o T9Boost religa o plano original.
- Um computador pode proibir a mudança por política. Nesse caso o erro aparece e nada muda.

## Testes

O cálculo é determinístico e cada bloco tem um resultado conhecido: um erro de cálculo é detectado, não estimado. As linhas de execução ficam abaixo da prioridade normal.

- Param com temperatura 3 °C acima do limite, com 15 segundos a partir de 1 °C abaixo dele, sem leitura por 15 segundos ou se um jogo abrir. Sem limite conhecido, usa 90 °C.
- Estabilidade, teste térmico e a busca por menos calor exigem a temperatura ativa. Benchmarks rápido e completo funcionam sem ela.
- Um teste de estabilidade é gravado antes de começar. Se o PC travar no meio, a próxima abertura avisa.
- A comparação recusa testes de tipos diferentes, em bateria e tomada, ou com outros programas usando o processador. Diferenças abaixo de 2% são tratadas como variação normal.

## Otimização inteligente

Observa em repouso, mede, mostra o resultado, pede autorização, aplica, espera esfriar, mede de novo e compara. "Menos calor" só mantém o ajuste com 3 °C ou 8% de consumo a menos. "Mais desempenho" só mantém com 2% ou mais, sem subir mais de 5 °C. Em qualquer outra saída, inclusive cancelar ou fechar o T9Boost no meio, o ajuste é desfeito.

## Por que não há controle direto

- **Tensão, PBO e Curve Optimizer**: AMD e Intel não publicam uma interface para outros programas. Escrever nesses registradores exigiria acesso não documentado.
- **Ventoinhas**: a placa-mãe informa conectores, não o que está ligado neles. Parar uma bomba de water cooler danifica o computador.
- **Intel XTU**: não funciona com a Integridade de Memória do Windows ligada. O T9Boost não recomenda desligá-la.

O assistente não descreve caminhos de menu da BIOS, porque eles mudam com a versão e não puderam ser confirmados no manual da placa.

## Fontes

- [PERFBOOSTMODE](https://learn.microsoft.com/windows-hardware/customize/power-settings/options-for-perf-state-engine-perfboostmode) e [opções de energia do processador](https://learn.microsoft.com/windows-hardware/customize/power-settings/configure-processor-power-management-options), Microsoft. Os nomes e valores também foram conferidos com `powercfg` no Windows Server 2025.
- [Ryzen 7 5800X](https://www.amd.com/en/products/processors/desktops/ryzen/5000-series/amd-ryzen-7-5800x.html): 3,8 GHz, 105 W, 90 °C, AMD
- [Curve Optimizer no Ryzen Master](https://www.amd.com/content/dam/amd/en/documents/products/software-tools/faq-curve-optimizer.pdf) e [Ryzen Master](https://www.amd.com/en/products/software/ryzen-master.html), AMD
- [Intel XTU](https://www.intel.com/content/www/us/en/download/17881/intel-extreme-tuning-utility-intel-xtu.html), Intel

## Conferir no seu computador

1. Ative a temperatura e veja se consumo, tensão e ventoinhas aparecem na Visão geral.
2. Em Benchmark, faça o completo e o térmico no plano original.
3. Em Perfis, aplique o Eco e repita os dois. Compare em Antes e depois.
4. Restaure e confira em Configurações do Windows ou com `powercfg /getactivescheme` que o plano voltou.
5. Jogue uma partida com o Equilibrado e outra com o Jogos, e compare em Desempenho.
6. Reinicie com um perfil ativo: ele deve continuar em uso.
