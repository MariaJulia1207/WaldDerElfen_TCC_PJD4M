using System.Collections;
using System.Collections.Generic;
using UnityEngine;

public class BossBruxa : MonoBehaviour, IBoss
{
    public enum BossState
    {
        Facil,
        Medio,
        Dificil
    }

    private enum EstadoAtual
    { Esperando, Preparando, Perseguindo, Knockback, Vulneravel, Invocando, Derrotado }

    // =========================================================
    // VIDA
    // =========================================================

    [Header("Vida")]
    [SerializeField] private int vidaMaxima = 60;

    private int vidaAtual;

    // =========================================================
    // REFERÊNCIAS
    // =========================================================

    [Header("Referências")]
    [SerializeField] private Transform jogador;
    [SerializeField] private Transform centroArena;
    [SerializeField] private BossArena bossArena;

    [Header("Diálogo Inicial")]
    [SerializeField] private DialogueData dialogoInicial;

    private bool dialogoInicialConcluido;
    private bool aguardandoDialogoInicial;

    // =========================================================
    // FÍSICA
    // =========================================================

    [Header("Física")]
    [SerializeField] private Rigidbody2D rb;

    [Tooltip("Colliders das paredes que fazem a Bruxa ficar vulnerável.")]
    [SerializeField] private List<Collider2D> paredesArena = new List<Collider2D>();

    [Tooltip("Força do recuo ao bater na parede.")]
    [SerializeField] private float forcaKnockbackParede = 2f;

    [Tooltip("Duração do recuo ao bater na parede.")]
    [SerializeField] private float duracaoKnockbackParede = 0.12f;

    // =========================================================
    // ATAQUE
    // =========================================================

    [Header("Ataque")]
    [SerializeField] private int danoAtaque = 1;

    [Header("Ataque de Projéteis")]
    [SerializeField] private ProjetilPool projetilPool;
    [SerializeField] private float raioOrbita = 1.2f;
    [SerializeField] private float velocidadeOrbita = 180f;
    [SerializeField] private float tempoOrbita = 1.5f;
    [SerializeField] private float tempoEntreProjeteis = 0.05f;

    private readonly List<Projetil> projetisAtivos = new List<Projetil>();
    private float anguloInicial;

    // =========================================================
    // ANIMAÇÃO
    // =========================================================

    [Header("Animação")]
    [SerializeField] private Animator anim;

    // =========================================================
    // FEEDBACK DE DANO
    // =========================================================

    [Header("Feedback de Dano")]
    [SerializeField] private ControladorFeedBackDano feedbackDano;

    // =========================================================
    // MORTE
    // =========================================================

    [Header("Morte")]
    [SerializeField] private ParticleSystem particulasMorte;
    [SerializeField] private float tempoAteParticulas = 1.5f;
    [SerializeField] private float tempoDoEfeitoMorte = 2f;

    // =========================================================
    // FASE
    // =========================================================

    [Header("Fase")]
    [SerializeField] private BossState faseAtual = BossState.Facil;

    [System.Serializable]
    public class ConfiguracaoFase
    {
        [Header("Movimento")]
        public float velocidadePerseguicao = 5f;

        [Header("Vulnerabilidade")]
        public float tempoVulneravel = 3f;

        [Header("Preparação")]
        public float tempoPreparacao = 0.6f;

        [Header("Distância para considerar que chegou")]
        public float distanciaParada = 0.1f;

        [Header("Projéteis")]
        public int quantidadeProjetis = 6;
        public float velocidadeProjetil = 5f;
    }

    [Header("Configuração - Fácil")]
    [SerializeField] private ConfiguracaoFase faseFacil;

    [Header("Configuração - Médio")]
    [SerializeField] private ConfiguracaoFase faseMedia;

    [Header("Configuração - Difícil")]
    [SerializeField] private ConfiguracaoFase faseDificil;

    // =========================================================
    // ESTADO
    // =========================================================

    private EstadoAtual estadoAtual = EstadoAtual.Esperando;

    private Vector2 ultimoPontoJogador;
    private Vector2 direcaoPerseguicao;
    private Vector2 direcaoKnockback;
    private Vector2 posicaoInicial;

    private float tempoPreparacao;
    private float tempoVulneravel;
    private float tempoKnockback;

    // =========================================================
    // CONFIGURAÇÃO DA FASE ATUAL
    // =========================================================

    private ConfiguracaoFase ConfiguracaoAtual
    {
        get
        {
            switch (faseAtual)
            {
                case BossState.Medio:
                    return faseMedia;

                case BossState.Dificil:
                    return faseDificil;

                default:
                    return faseFacil;
            }
        }
    }

    // =========================================================
    // AWAKE
    // =========================================================

    private void Awake()
    {
        posicaoInicial = transform.position;
        vidaAtual = vidaMaxima;

        if (rb == null)
            rb = GetComponent<Rigidbody2D>();

        if (anim == null)
            anim = GetComponent<Animator>();

        if (feedbackDano == null)
            feedbackDano = GetComponent<ControladorFeedBackDano>();
    }

    // =========================================================
    // UPDATE
    // =========================================================

    private void Update()
    {
        if (estadoAtual == EstadoAtual.Derrotado)
            return;

        switch (estadoAtual)
        {
            case EstadoAtual.Esperando:
                AtualizarIdle();
                break;

            case EstadoAtual.Preparando:
                AtualizarPreparacao();
                break;

            case EstadoAtual.Vulneravel:
                AtualizarVulnerabilidade();
                break;
        }
    }

    // =========================================================
    // FIXED UPDATE
    // =========================================================

    private void FixedUpdate()
    {
        if (estadoAtual == EstadoAtual.Perseguindo)
        {
            AtualizarPerseguicao();
        }
        else if (estadoAtual == EstadoAtual.Knockback)
        {
            AtualizarKnockback();
        }
    }

    // =========================================================
    // IDLE
    // =========================================================

    private void AtualizarIdle()
    {
        if (rb != null)
            rb.linearVelocity = Vector2.zero;

        if (anim != null)
        {
            anim.SetBool("IsMoving", false);
            anim.SetBool("IsVulnerable", false);
            anim.SetBool("IsDead", false);
            anim.SetBool("IsInvocando", false);
        }
    }

    // =========================================================
    // INICIAR BOSS
    // =========================================================

    public void IniciarBoss()
    {
        if (estadoAtual != EstadoAtual.Esperando)
            return;

        EncontrarJogador();

        if (jogador == null)
        {
            Debug.LogWarning("BossBruxa: Player não encontrado.");
            return;
        }

        Debug.Log("BossBruxa: combate iniciado!");

        if (!dialogoInicialConcluido && dialogoInicial != null)
        {
            aguardandoDialogoInicial = true;
            BossDialogueManager.Instance.StartBossDialogue(dialogoInicial, this);
            return;
        }

        IniciarPreparacao();
    }

    public void ConcluirDialogoInicial()
    {
        if (!aguardandoDialogoInicial)
            return;

        aguardandoDialogoInicial = false;
        dialogoInicialConcluido = true;

        Debug.Log("BossBruxa: diálogo inicial concluído.");
        IniciarPreparacao();
    }

    // =========================================================
    // RESETAR BOSS (RESET DE GAMEPLAY E RESTART DE MORTE)
    // =========================================================

    public void ResetarBoss()
    {
        StopAllCoroutines();
        LimparProjeteisAtivos();

        vidaAtual = vidaMaxima;
        faseAtual = BossState.Facil;
        estadoAtual = EstadoAtual.Esperando;

        if (rb != null)
        {
            rb.linearVelocity = Vector2.zero;
            rb.simulated = true;
            rb.position = posicaoInicial;
        }
        transform.position = posicaoInicial;

        if (anim != null)
        {
            anim.SetBool("IsMoving", false);
            anim.SetBool("IsVulnerable", false);
            anim.SetBool("IsDead", false);
            anim.SetBool("IsInvocando", false);
            anim.Play("Idle", 0, 0f);
        }

        Debug.Log("BossBruxa: resetada para o estado inicial.");
    } 


    // =========================================================
    // ENCONTRAR PLAYER
    // =========================================================

    private void EncontrarJogador()
    {
        if (jogador != null)
            return;

        GameObject playerObject = GameObject.FindGameObjectWithTag("Player");

        if (playerObject != null)
            jogador = playerObject.transform;
    }

    // =========================================================
    // PREPARAÇÃO
    // =========================================================

    private void IniciarPreparacao()
    {
        estadoAtual = EstadoAtual.Preparando;
        tempoPreparacao = ConfiguracaoAtual.tempoPreparacao;

        if (rb != null)
            rb.linearVelocity = Vector2.zero;

        if (anim != null)
        {
            anim.SetBool("IsMoving", false);
            anim.SetBool("IsVulnerable", false);
            anim.SetBool("IsDead", false);
        }

        AtualizarDirecaoParaJogador();
    }

    private void AtualizarPreparacao()
    {
        if (rb != null)
            rb.linearVelocity = Vector2.zero;

        AtualizarDirecaoParaJogador();

        tempoPreparacao -= Time.deltaTime;

        if (tempoPreparacao <= 0f)
        {
            IniciarPerseguicao();
        }
    }

    // =========================================================
    // INICIAR PERSEGUIÇÃO
    // =========================================================

    private void IniciarPerseguicao()
    {
        EncontrarJogador();

        if (jogador == null)
            return;

        estadoAtual = EstadoAtual.Perseguindo;

        ultimoPontoJogador = jogador.position;
        direcaoPerseguicao = (ultimoPontoJogador - rb.position).normalized;

        if (direcaoPerseguicao.sqrMagnitude < 0.001f)
        {
            direcaoPerseguicao = Vector2.down;
        }

        AtualizarBlendTree(direcaoPerseguicao);

        if (anim != null)
        {
            anim.SetBool("IsMoving", true);
            anim.SetBool("IsVulnerable", false);
            anim.SetBool("IsDead", false);
        }
    }

    // =========================================================
    // PERSEGUIÇÃO
    // =========================================================

    private void AtualizarPerseguicao()
    {
        Vector2 posicaoAtual = rb.position;

        Vector2 novaPosicao = Vector2.MoveTowards(
            posicaoAtual,
            ultimoPontoJogador,
            ConfiguracaoAtual.velocidadePerseguicao * Time.fixedDeltaTime
        );

        rb.MovePosition(novaPosicao);

        AtualizarBlendTree(direcaoPerseguicao);

        if (Vector2.Distance(novaPosicao, ultimoPontoJogador) <= ConfiguracaoAtual.distanciaParada)
        {
            rb.MovePosition(ultimoPontoJogador);
            rb.linearVelocity = Vector2.zero;

            IniciarPreparacao();
        }
    }

    // =========================================================
    // BLEND TREE
    // =========================================================

    private void AtualizarDirecaoParaJogador()
    {
        if (jogador == null)
            return;

        Vector2 direcao = (jogador.position - transform.position).normalized;
        AtualizarBlendTree(direcao);
    }

    private void AtualizarBlendTree(Vector2 direcao)
    {
        if (direcao.sqrMagnitude <= 0.001f || anim == null)
            return;

        anim.SetFloat("MoveX", direcao.x);
        anim.SetFloat("MoveY", direcao.y);
    }

    // =========================================================
    // COLISÃO
    // =========================================================

    private void OnCollisionEnter2D(Collision2D collision)
    {
        ProcessarColisao(collision);
    }

    private void OnCollisionStay2D(Collision2D collision)
    {
        ProcessarColisao(collision);
    }

    private void ProcessarColisao(Collision2D collision)
    {
        if (estadoAtual != EstadoAtual.Perseguindo)
            return;

        if (collision.gameObject.CompareTag("Player"))
        {
            CausarDanoNoJogador(collision.gameObject);
            PararAposAtingirJogador();
            return;
        }

        if (EhParede(collision))
        {
            IniciarKnockbackParede();
        }
    }

    private bool EhParede(Collision2D collision)
    {
        // Checa se o colisor principal atingido está na lista de paredes
        if (paredesArena != null && paredesArena.Count > 0)
        {
            if (paredesArena.Contains(collision.collider))
                return true;

            foreach (ContactPoint2D contato in collision.contacts)
            {
                if (paredesArena.Contains(contato.collider))
                    return true;
            }
        }

        // Fallback de segurança caso a parede tenha a Tag "Parede"
        if (collision.gameObject.CompareTag("Parede"))
            return true;

        return false;
    }

    private void PararAposAtingirJogador()
    {
        if (estadoAtual != EstadoAtual.Perseguindo)
            return;

        rb.linearVelocity = Vector2.zero;
        estadoAtual = EstadoAtual.Esperando;

        if (anim != null)
        {
            anim.SetBool("IsMoving", false);
            anim.SetBool("IsVulnerable", false);
            anim.SetBool("IsDead", false);
            anim.SetBool("IsInvocando", false);
        }

        StartCoroutine(EscolherProximoAtaque());
    }

    private IEnumerator EscolherProximoAtaque()
    {
        yield return new WaitForSeconds(0.25f);

        if (estadoAtual == EstadoAtual.Derrotado)
            yield break;

        bool usarProjeteis = Random.value < 0.5f;

        if (usarProjeteis)
        {
            StartCoroutine(AtaqueProjetis());
        }
        else
        {
            IniciarPreparacao();
        }
    }

    // =========================================================
    // KNOCKBACK
    // =========================================================

    private void IniciarKnockbackParede()
    {
        if (estadoAtual != EstadoAtual.Perseguindo)
            return;

        estadoAtual = EstadoAtual.Knockback;
        direcaoKnockback = -direcaoPerseguicao.normalized;
        tempoKnockback = duracaoKnockbackParede;

        rb.linearVelocity = Vector2.zero;

        if (anim != null)
            anim.SetBool("IsMoving", false);
    }

    private void AtualizarKnockback()
    {
        rb.linearVelocity = Vector2.zero;

        Vector2 novaPosicao = rb.position + direcaoKnockback * forcaKnockbackParede * Time.fixedDeltaTime;
        rb.MovePosition(novaPosicao);

        tempoKnockback -= Time.fixedDeltaTime;

        if (tempoKnockback <= 0f)
        {
            rb.linearVelocity = Vector2.zero;
            ComecarVulnerabilidade();
        }
    }

    // =========================================================
    // DANO AO PLAYER
    // =========================================================

    private void CausarDanoNoJogador(GameObject player)
    {
        player.SendMessage("ReceberDano", danoAtaque, SendMessageOptions.DontRequireReceiver);
    }

    // =========================================================
    // VULNERABILIDADE
    // =========================================================

    private void ComecarVulnerabilidade()
    {
        if (estadoAtual != EstadoAtual.Knockback)
            return;

        estadoAtual = EstadoAtual.Vulneravel;
        tempoVulneravel = ConfiguracaoAtual.tempoVulneravel;

        rb.linearVelocity = Vector2.zero;

        if (anim != null)
        {
            anim.SetBool("IsMoving", false);
            anim.SetBool("IsVulnerable", true);
            anim.SetBool("IsDead", false);
            anim.Play("Vulnerable", 0, 0f);
        }
    }

    private void AtualizarVulnerabilidade()
    {
        rb.linearVelocity = Vector2.zero;

        tempoVulneravel -= Time.deltaTime;

        if (tempoVulneravel <= 0f)
        {
            if (anim != null)
                anim.SetBool("IsVulnerable", false);

            VoltarAoCentro();
        }
    }

    // =========================================================
    // VOLTAR AO CENTRO
    // =========================================================

    private void VoltarAoCentro()
    {
        if (centroArena != null)
        {
            rb.position = centroArena.position;
        }

        if (anim != null)
        {
            anim.SetBool("IsVulnerable", false);
            anim.SetBool("IsMoving", false);
        }

        StartCoroutine(AtaqueProjetis());
    }

    // =========================================================
    // RECEBER DANO
    // =========================================================

    public void ReceberDano(int dano)
    {
        if (estadoAtual != EstadoAtual.Vulneravel)
            return;

        vidaAtual -= dano;

        // Toca o efeito sonoro de dano
        SoundEffectManager.Play("EnemyDamage");

        if (feedbackDano != null)
        {
            feedbackDano.ExecutarFeedback();
        }

        if (vidaAtual <= 0)
        {
            vidaAtual = 0;
            Morrer();
            return;
        }

        AtualizarFase();
    }

    // =========================================================
    // FASES
    // =========================================================

    private void AtualizarFase()
    {
        float porcentagemVida = (float)vidaAtual / vidaMaxima;

        if (porcentagemVida <= 0.33f)
        {
            faseAtual = BossState.Dificil;
        }
        else if (porcentagemVida <= 0.66f)
        {
            faseAtual = BossState.Medio;
        }
        else
        {
            faseAtual = BossState.Facil;
        }
    }

    // =========================================================
    // MORTE
    // =========================================================

    private void Morrer()
    {
        if (estadoAtual == EstadoAtual.Derrotado)
            return;

        StopAllCoroutines();
        LimparProjeteisAtivos();

        estadoAtual = EstadoAtual.Derrotado;

        rb.linearVelocity = Vector2.zero;
        rb.simulated = false;

        if (anim != null)
        {
            anim.SetBool("IsMoving", false);
            anim.SetBool("IsVulnerable", false);
            anim.SetBool("IsInvocando", false);
            anim.SetBool("IsDead", true);
            anim.Play("Death", 0, 0f);
        }

        Debug.Log("BossBruxa: derrotada!");
        StartCoroutine(SequenciaMorte());
    } 

    private IEnumerator SequenciaMorte()
    {
        yield return new WaitForSeconds(tempoAteParticulas);

        if (particulasMorte != null)
        {
            ParticleSystem efeito = Instantiate(
                particulasMorte,
                transform.position,
                Quaternion.identity
            );

            efeito.Play();
        }

        yield return new WaitForSeconds(tempoDoEfeitoMorte);

        if (bossArena != null)
        {
            bossArena.BossDerrotado();
        }

        Destroy(gameObject);
    }

    // =========================================================
    // PROJÉTEIS
    // =========================================================

    private IEnumerator AtaqueProjetis()
    {
        estadoAtual = EstadoAtual.Invocando;
        rb.linearVelocity = Vector2.zero;

        if (anim != null)
        {
            anim.SetBool("IsMoving", false);
            anim.SetBool("IsVulnerable", false);
            anim.SetBool("IsDead", false);
            anim.SetBool("IsInvocando", true);
        }

        projetisAtivos.Clear();
        anguloInicial = 0f;

        int quantidade = ConfiguracaoAtual.quantidadeProjetis;
        float velocidade = ConfiguracaoAtual.velocidadeProjetil;

        for (int i = 0; i < quantidade; i++)
        {
            Projetil projetil = projetilPool.Pegar();
            float angulo = anguloInicial + (360f / quantidade) * i;
            float radianos = angulo * Mathf.Deg2Rad;

            Vector2 offset = new Vector2(Mathf.Cos(radianos), Mathf.Sin(radianos)) * raioOrbita;
            projetil.transform.position = (Vector2)transform.position + offset;

            projetisAtivos.Add(projetil);
            yield return new WaitForSeconds(tempoEntreProjeteis);
        }

        float tempo = 0f;

        while (tempo < tempoOrbita)
        {
            tempo += Time.deltaTime;
            anguloInicial += velocidadeOrbita * Time.deltaTime;

            for (int i = 0; i < projetisAtivos.Count; i++)
            {
                Projetil projetil = projetisAtivos[i];

                if (projetil == null || !projetil.gameObject.activeSelf)
                    continue;

                float angulo = anguloInicial + (360f / quantidade) * i;
                float radianos = angulo * Mathf.Deg2Rad;

                Vector2 offset = new Vector2(Mathf.Cos(radianos), Mathf.Sin(radianos)) * raioOrbita;
                projetil.transform.position = (Vector2)transform.position + offset;
            }

            yield return null;
        }

        for (int i = 0; i < projetisAtivos.Count; i++)
        {
            Projetil projetil = projetisAtivos[i];

            if (projetil == null || !projetil.gameObject.activeSelf)
                continue;

            float angulo = anguloInicial + (360f / quantidade) * i;
            float radianos = angulo * Mathf.Deg2Rad;

            Vector2 direcao = new Vector2(Mathf.Cos(radianos), Mathf.Sin(radianos));
            projetil.Disparar(direcao, velocidade);
        }

        projetisAtivos.Clear();

        if (anim != null)
            anim.SetBool("IsInvocando", false);

        yield return new WaitForSeconds(0.2f);

        IniciarPreparacao();
    }

    // =========================================================
    // LIMPAR PROJÉTEIS ATIVOS
    // =========================================================

    private void LimparProjeteisAtivos()
    {
        for (int i = 0; i < projetisAtivos.Count; i++)
        {
            Projetil projetil = projetisAtivos[i];

            if (projetil != null && projetil.gameObject.activeSelf)
            {
                projetil.RetornarAoPool();
            }
        }

        projetisAtivos.Clear();
    } 

    // =========================================================
    // ACESSORES / IBOSS
    // =========================================================

    public bool EstaVulneravel() => estadoAtual == EstadoAtual.Vulneravel;
    public int GetVidaAtual() => vidaAtual;
    public BossState GetFaseAtual() => faseAtual;
    public bool EstaMorto() => estadoAtual == EstadoAtual.Derrotado;
}