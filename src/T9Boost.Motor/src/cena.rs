//! O que uma janela mostra. Só dados: quem desenha não sabe o que é um widget, e uma cena igual à anterior não é desenhada de novo.

#[derive(Clone, Copy, PartialEq, Debug)]
pub struct Cor(pub f32, pub f32, pub f32, pub f32);

#[derive(Clone, Copy, PartialEq, Debug)]
pub enum Lado {
    Esquerda,
    Meio,
}

#[derive(Clone, PartialEq, Debug)]
pub enum Parte {
    /// Fundo ou quadro de cantos arredondados: x, y, largura, altura.
    Quadro { lugar: [f32; 4], raio: f32, cor: Cor },
    Texto { lugar: [f32; 4], tamanho: f32, forte: bool, lado: Lado, cor: Cor, texto: String },
    /// Linha do histórico: pontos já no lugar.
    Linha { pontos: Vec<(f32, f32)>, grossura: f32, cor: Cor },
}

#[derive(Clone, PartialEq, Debug, Default)]
pub struct Cena {
    pub largura: u32,
    pub altura: u32,
    pub partes: Vec<Parte>,
}
