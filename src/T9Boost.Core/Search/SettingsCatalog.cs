namespace T9Boost.Core.Search;

/// <param name="Address">Endereço documentado do aplicativo Configurações.</param>
public sealed record SettingsPage(string Name, string Address, string Words);

/// <summary>Páginas do aplicativo Configurações, pelos endereços ms-settings que a Microsoft documenta.</summary>
public static class SettingsCatalog
{
    public static readonly IReadOnlyList<SettingsPage> Pages =
    [
        new("Tela", "ms-settings:display", "monitor resolucao escala brilho hdr"), new("Taxa de atualização e tela avançada", "ms-settings:display-advanced", "hz hertz monitor"), new("Luz noturna", "ms-settings:nightlight", "azul"),
        new("Som", "ms-settings:sound", "audio volume alto-falante microfone fone"), new("Mixer de volume", "ms-settings:apps-volume", "som aplicativos"), new("Notificações", "ms-settings:notifications", "nao perturbe avisos"), new("Foco", "ms-settings:quiethours", "concentracao nao perturbe"),
        new("Energia e suspensão", "ms-settings:powersleep", "bateria tela desligar"), new("Economia de bateria", "ms-settings:batterysaver", "energia"), new("Armazenamento", "ms-settings:storagesense", "disco espaco"), new("Multitarefa", "ms-settings:multitasking", "janelas ajustar areas de trabalho"),
        new("Sobre o computador", "ms-settings:about", "sistema processador memoria versao windows nome"), new("Área de trabalho remota", "ms-settings:remotedesktop", "acesso"), new("Recuperação", "ms-settings:recovery", "restaurar redefinir"), new("Ativação", "ms-settings:activation", "licenca chave"),
        new("Bluetooth e dispositivos", "ms-settings:bluetooth", "fone controle parear"), new("Impressoras e scanners", "ms-settings:printers", "impressora"), new("Mouse", "ms-settings:mousetouchpad", "ponteiro rolagem cursor"), new("Touchpad", "ms-settings:devices-touchpad", "gestos"), new("USB", "ms-settings:usb", "conexao"),
        new("Rede e internet", "ms-settings:network-status", "conexao ip"), new("Wi-Fi", "ms-settings:network-wifi", "rede sem fio internet"), new("Ethernet", "ms-settings:network-ethernet", "cabo rede"), new("VPN", "ms-settings:network-vpn", "rede"), new("Modo avião", "ms-settings:network-airplanemode", "sem fio"), new("Hotspot móvel", "ms-settings:network-mobilehotspot", "compartilhar internet"), new("Proxy", "ms-settings:network-proxy", "rede"),
        new("Personalização", "ms-settings:personalization", "aparencia"), new("Tela de fundo", "ms-settings:personalization-background", "papel de parede wallpaper"), new("Cores", "ms-settings:colors", "tema claro escuro transparencia destaque"), new("Temas", "ms-settings:themes", "aparencia"), new("Tela de bloqueio", "ms-settings:lockscreen", "imagem"), new("Barra de tarefas", "ms-settings:taskbar", "icones"), new("Iniciar", "ms-settings:personalization-start", "menu"), new("Fontes", "ms-settings:fonts", "letras tipografia"),
        new("Aplicativos instalados", "ms-settings:appsfeatures", "desinstalar programas remover"), new("Aplicativos padrão", "ms-settings:defaultapps", "navegador abrir com"), new("Inicialização", "ms-settings:startupapps", "programas ligar"), new("Recursos opcionais", "ms-settings:optionalfeatures", "componentes"),
        new("Sua conta", "ms-settings:yourinfo", "usuario foto"), new("Opções de entrada", "ms-settings:signinoptions", "senha pin windows hello digital"), new("Outros usuários", "ms-settings:otherusers", "contas familia"),
        new("Data e hora", "ms-settings:dateandtime", "relogio fuso"), new("Idioma e região", "ms-settings:regionlanguage", "teclado portugues"), new("Digitação", "ms-settings:typing", "teclado corretor"),
        new("Modo de Jogo", "ms-settings:gaming-gamemode", "jogos desempenho"), new("Capturas de jogos", "ms-settings:gaming-gamedvr", "gravar xbox"), new("Elementos gráficos", "ms-settings:display-advancedgraphics", "gpu placa de video jogos"),
        new("Acessibilidade", "ms-settings:easeofaccess", "leitor lupa contraste"), new("Efeitos visuais", "ms-settings:easeofaccess-visualeffects", "animacao transparencia"), new("Tamanho do texto", "ms-settings:easeofaccess-display", "letra"),
        new("Câmera", "ms-settings:privacy-webcam", "privacidade permissao"), new("Microfone", "ms-settings:privacy-microphone", "privacidade permissao"), new("Localização", "ms-settings:privacy-location", "privacidade gps"), new("Pesquisa do Windows", "ms-settings:cortana-windowssearch", "indexacao"),
        new("Windows Update", "ms-settings:windowsupdate", "atualizacao atualizar"), new("Segurança do Windows", "ms-settings:windowsdefender", "antivirus defender firewall"), new("Solução de problemas", "ms-settings:troubleshoot", "reparo"),
    ];
}
