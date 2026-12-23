# References

Use this bibliography to trace an UltraDES or UltraDES.MaxPlus technique back to its foundations. Each section links to the corresponding guides. Some works introduce the mathematical model; others describe specific algorithms or alternative approaches. The guides explain which variants the library supports.

## Supervisory control

[Getting Started](Getting-Started) · [Automata Modeling](Automata-Modeling) · [Supervisory Control](Supervisory-Control)

For a first course, start with Cassandras and Lafortune. For the question of how much legal behavior a supervisor can preserve, read the two 1987 papers together.

- C. G. Cassandras and S. Lafortune, [“Introduction to Discrete Event Systems”](https://doi.org/10.1007/978-0-387-68612-7), 2nd ed., Springer, 2008.
- W. M. Wonham and K. Cai, [“Supervisory Control of Discrete-Event Systems”](https://doi.org/10.1007/978-3-319-77452-7), Springer (Communications and Control Engineering), 2019.
- R. Kumar and V. K. Garg, [“Modeling and Control of Logical Discrete Event Systems”](https://doi.org/10.1007/978-1-4615-2217-1), Kluwer/Springer, 1995.
- P. J. Ramadge and W. M. Wonham, [“Supervisory Control of a Class of Discrete Event Processes”](https://doi.org/10.1137/0325013), SIAM Journal on Control and Optimization 25(1), 206–230, 1987.
- W. M. Wonham and P. J. Ramadge, [“On the Supremal Controllable Sublanguage of a Given Language”](https://doi.org/10.1137/0325036), SIAM Journal on Control and Optimization 25(3), 637–659, 1987.
- P. J. G. Ramadge and W. M. Wonham, [“The control of discrete event systems”](https://doi.org/10.1109/5.21072), Proceedings of the IEEE 77(1), 81–98, 1989.

## Modular and compositional control

[Supervisory Control](Supervisory-Control) · [Automata Operations and Equivalences](Automata-Operations-and-Equivalences) · [Fast Supervisor Reduction](Fast-Supervisor-Reduction)

### Local synthesis and supervisor reduction

- W. M. Wonham and P. J. Ramadge, [“Modular supervisory control of discrete-event systems”](https://doi.org/10.1007/BF02551233), Mathematics of Control, Signals, and Systems 1(1), 13–30, 1988.
- M. H. de Queiroz and J. E. R. Cury, [“Modular Supervisory Control of Large Scale Discrete Event Systems”](https://doi.org/10.1007/978-1-4615-4493-7_10), in Discrete Event Systems: Analysis and Control (WODES 2000), Kluwer, 103–110, 2000.
- R. Su and W. M. Wonham, [“Supervisor Reduction for Discrete-Event Systems”](https://doi.org/10.1023/B:DISC.0000005009.40749.b6), Discrete Event Dynamic Systems 14(1), 31–53, 2004.
- K. Cai and W. M. Wonham, [“Supervisor Localization: A Top-Down Approach to Distributed Control of Discrete-Event Systems”](https://doi.org/10.1109/TAC.2009.2039237), IEEE Transactions on Automatic Control 55(3), 605–618, 2010.
- R. Su, J. H. van Schuppen and J. E. Rooda, [“Aggregative Synthesis of Distributed Supervisors Based on Automaton Abstraction”](https://doi.org/10.1109/TAC.2010.2042342), IEEE Transactions on Automatic Control 55(7), 1627–1640, 2010.
- Y. Liu, L. Wu, R. Zhang, Z. Cai and K. Cai, [“A new algorithm for supervisor reduction/localisation of discrete-event systems”](https://doi.org/10.1080/00207179.2024.2332518), International Journal of Control 98(2), 481–491, 2025.

### Conflict checks, abstraction, and nonblocking synthesis

- R. Malik, D. Streader and S. Reeves, [“Conflicts and Fair Testing”](https://doi.org/10.1142/S012905410600411X), International Journal of Foundations of Computer Science 17(4), 797–813, 2006.
- H. Flordal and R. Malik, [“Compositional Verification in Supervisory Control”](https://doi.org/10.1137/070695526), SIAM Journal on Control and Optimization 48(3), 1914–1938, 2009.
- P. N. Pena, J. E. R. Cury and S. Lafortune, [“Verification of Nonconflict of Supervisors Using Abstractions”](https://doi.org/10.1109/TAC.2009.2031730), IEEE Transactions on Automatic Control 54(12), 2803–2815, 2009.
- S. Mohajerani, R. Malik and M. Fabian, [“A Framework for Compositional Synthesis of Modular Nonblocking Supervisors”](https://doi.org/10.1109/TAC.2013.2283109), IEEE Transactions on Automatic Control 59(1), 150–162, 2014.

## Hierarchical supervisory control

[Hierarchical Supervisory Control](Hierarchical-Supervisory-Control) · [Supervisory Control](Supervisory-Control) · [Observers, Diagnosability, and Detectability](Observer-Diagnosability-and-Detectability)

Zhong and Wonham introduced vocalization and Output Control Consistency (OCC); Wong and Wonham formalized reporter maps and observer-based hierarchical control; Schmidt and Breindl introduced Local Control Consistency (LCC) for maximally permissive hierarchies; Leduc et al. and Hill et al. developed single- and multi-level Hierarchical Interface-Based Supervisory Control (HISC); Rohloff and Lafortune and Moormann et al. established symmetry and isomorphism-preserving synthesis for replicated modules.

- H. Zhong and W. M. Wonham, [“On the Consistency of Hierarchical Supervision in Discrete-Event Systems”](https://doi.org/10.1109/9.58555), *IEEE Transactions on Automatic Control*, 35(10), 1125–1134, 1990.
- K. C. Wong and W. M. Wonham, [“Hierarchical Control of Discrete-Event Systems”](https://doi.org/10.1007/BF01797154), *Discrete Event Dynamic Systems*, 6(3), 241–273, 1996.
- K. C. Wong and W. M. Wonham, [“Modular Control and Coordination of Discrete-Event Systems”](https://doi.org/10.1023/A:1008256013863), *Discrete Event Dynamic Systems*, 8(3), 247–297, 1998.
- R. J. Leduc, B. A. Brandin, M. Lawford, and W. M. Wonham, [“Hierarchical Interface-Based Supervisory Control — Part I: Serial Case”](https://doi.org/10.1109/TAC.2005.854616), *IEEE Transactions on Automatic Control*, 50(9), 1322–1335, 2005.
- R. J. Leduc, M. Lawford, and W. M. Wonham, [“Hierarchical Interface-Based Supervisory Control — Part II: Parallel Case”](https://doi.org/10.1109/TAC.2005.854617), *IEEE Transactions on Automatic Control*, 50(9), 1336–1348, 2005.
- K. Rohloff and S. Lafortune, [“Symmetry Reductions for a Class of Discrete-Event Systems”](https://doi.org/10.1109/CDC.2004.1428603), *Proceedings of the 43rd IEEE Conference on Decision and Control (CDC)*, pp. 3488–3493, 2004.
- K. Rohloff and S. Lafortune, [“The Verification and Control of Interacting Similar Discrete-Event Systems”](https://doi.org/10.1137/040610209), *SIAM Journal on Control and Optimization*, 45(2), 634–667, 2006.
- K. Schmidt, T. Moor, and S. Perk, [“Nonblocking Hierarchical Control of Decentralized Discrete Event Systems”](https://doi.org/10.1109/TAC.2008.929393), *IEEE Transactions on Automatic Control*, 53(10), 2252–2265, 2008.
- K. Schmidt and C. Breindl, “On Maximal Permissiveness of Hierarchical and Modular Supervisory Control Approaches for Discrete Event Systems”, *Proceedings of the 9th International Workshop on Discrete Event Systems (WODES)*, pp. 462–467, 2008.
- K. Schmidt and C. Breindl, [“Maximally Permissive Hierarchical Control of Decentralized Discrete Event Systems”](https://doi.org/10.1109/TAC.2010.2067250), *IEEE Transactions on Automatic Control*, 56(4), 723–737, 2011.
- R. C. Hill, J. E. R. Cury, M. H. de Queiroz, D. M. Tilbury, and S. Lafortune, [“Multi-level hierarchical interface-based supervisory control”](https://doi.org/10.1016/j.automatica.2010.04.002), *Automatica*, 46(7), 1152–1164, 2010.
- L. Moormann, J. M. van de Mortel-Fronczak, W. J. Fokkink, P. Maessen, and J. E. Rooda, [“Supervisory control synthesis for large-scale systems with isomorphisms”](https://doi.org/10.1016/j.conengprac.2021.104902), *Control Engineering Practice*, 115, 104902, 2021.

## Partial observation and decentralization

[Supervisory Control](Supervisory-Control) · [Observers, Diagnosability, and Detectability](Observer-Diagnosability-and-Detectability)

### Observers, normality, and relative observability

- F. Lin and W. M. Wonham, [“On observability of discrete-event systems”](https://doi.org/10.1016/0020-0255(88)90001-1), Information Sciences 44(3), 173–198, 1988.
- H. Cho and S. I. Marcus, “Supremal and Maximal Sublanguages Arising in Supervisor Synthesis Problems with Partial Observations”, Mathematical Systems Theory 22, 1989.
- R. D. Brandt, V. Garg, R. Kumar, F. Lin, S. I. Marcus and W. M. Wonham, “Formulas for Calculating Supremal Controllable and Normal Sublanguages”, Systems & Control Letters 15, 1990.
- L. Feng and W. M. Wonham, [“On the Computation of Natural Observers in Discrete-Event Systems”](https://doi.org/10.1007/s10626-008-0054-3), Discrete Event Dynamic Systems 20(1), 63–102, 2010 (online 2008).
- K. Cai, R. Zhang and W. M. Wonham, [“Relative Observability of Discrete-Event Systems and Its Supremal Sublanguages”](https://doi.org/10.1109/TAC.2014.2341891), IEEE Transactions on Automatic Control 60(3), 659–670, 2015.

### Local decisions and coobservability

- F. Lin and W. M. Wonham, [“Decentralized control and coordination of discrete-event systems with partial observation”](https://doi.org/10.1109/9.61009), IEEE Transactions on Automatic Control 35(12), 1330–1337, 1990.
- K. Rudie and W. M. Wonham, “Think Globally, Act Locally: Decentralized Supervisory Control”, IEEE Transactions on Automatic Control 37, 1992.
- T.-S. Yoo and S. Lafortune, [“A General Architecture for Decentralized Supervisory Control of Discrete-Event Systems”](https://doi.org/10.1023/A:1015625600613), Discrete Event Dynamic Systems 12, 2002.
- K. Cai, R. Zhang and W. M. Wonham, [“Relative coobservability for decentralised supervisory control of discrete-event systems”](https://doi.org/10.1080/00207179.2017.1397754), International Journal of Control 92(7), 2019.

## Opacity

[Opacity Analysis and Enforcement](Opacity-Analysis-and-Enforcement) · [Opacity Obfuscation and Edit Functions](Opacity-Obfuscation-and-Edit-Functions) · [Observers, Diagnosability, and Detectability](Observer-Diagnosability-and-Detectability)

### What an observer can infer

- A. Saboori and C. N. Hadjicostis, [“Notions of security and opacity in discrete event systems”](https://doi.org/10.1109/CDC.2007.4434515), 46th IEEE CDC, 5056–5061, 2007.
- F. Lin, [“Opacity of discrete event systems and its applications”](https://doi.org/10.1016/j.automatica.2011.01.002), Automatica 47(3), 496–503, 2011.
- Y.-C. Wu and S. Lafortune, [“Comparative analysis of related notions of opacity in centralized and coordinated architectures”](https://doi.org/10.1007/s10626-012-0145-z), Discrete Event Dynamic Systems 23(3), 307–339, 2013.
- A. Saboori and C. N. Hadjicostis, [“Verification of initial-state opacity in security applications of discrete event systems”](https://doi.org/10.1016/j.ins.2013.05.033), Information Sciences 246, 115–132, 2013.

### Past states, two-way observers, and enforcement

- A. Saboori and C. N. Hadjicostis, [“Verification of K-Step Opacity and Analysis of Its Complexity”](https://doi.org/10.1109/TASE.2011.2106775), IEEE Transactions on Automation Science and Engineering 8(3), 549–559, 2011.
- A. Saboori and C. N. Hadjicostis, [“Verification of Infinite-Step Opacity and Complexity Considerations”](https://doi.org/10.1109/TAC.2011.2173774), IEEE Transactions on Automatic Control 57(5), 1265–1269, 2012.
- X. Yin and S. Lafortune, “A New Approach for the Verification of Infinite-Step and K-Step Opacity Using Two-Way Observers”, Automatica 80, 2017.
- J. Dubreil, P. Darondeau and H. Marchand, [“Supervisory Control for Opacity”](https://doi.org/10.1109/TAC.2010.2042008), IEEE Transactions on Automatic Control 55, 2010.
- Y. Falcone and H. Marchand, [“Enforcement and Validation (at Runtime) of Various Notions of Opacity”](https://doi.org/10.1007/s10626-014-0196-4), Discrete Event Dynamic Systems 25, 2015.
- R. J. Barcelos and J. C. Basilio, [“Enforcing current-state opacity through shuffle and deletions of event observations”](https://doi.org/10.1016/j.automatica.2021.109836), Automatica 133, 109836, 2021.
- R. J. Barcelos and J. C. Basilio, [“Ensuring utility while enforcing current-state opacity”](https://doi.org/10.1016/j.ifacol.2023.10.962), IFAC-PapersOnLine 56(2), 4595–4600, 2023.
- L. N. R. Reis, L. K. Carvalho and M. V. Moreira, [“Enforcing current-state opacity of Cyber-Physical Systems with multiple channels using event replacements”](https://doi.org/10.1016/j.ifacol.2024.07.002), IFAC-PapersOnLine 58(1), 7–12, 2024.
- W. Duan, Ruotian Liu, M. P. Fanti, C. N. Hadjicostis and Z. Li, [“Opacity Enforcement by Edit Functions Under Incomparable Observations”](https://arxiv.org/abs/2410.08471), arXiv:2410.08471, 2024/2025.
- Shoma Matsui, K. Cai and K. Rudie, [“Distributed Secret Securing in Discrete-Event Systems”](https://doi.org/10.23919/ACC60939.2024.10644775), ACC 2024, [arXiv:2402.08878](https://arxiv.org/abs/2402.08878).

## Diagnosability and detectability

[Observers, Diagnosability, and Detectability](Observer-Diagnosability-and-Detectability) · [Repeated and Robust Fault Diagnosis](Repeated-and-Robust-Fault-Diagnosis) · [Fault Prognosis and Active Diagnosis](Fault-Prognosis-and-Active-Diagnosis) · [Petri Nets](Petri-Nets)

### Fault diagnosis, verification, and prediction

- M. Sampath, R. Sengupta, S. Lafortune, K. Sinnamohideen and D. Teneketzis, [“Diagnosability of discrete-event systems”](https://doi.org/10.1109/9.412626), IEEE Transactions on Automatic Control 40(9), 1555–1575, 1995.
- S. Jiang, Z. Huang, V. Chandra and R. Kumar, [“A polynomial algorithm for testing diagnosability of discrete-event systems”](https://doi.org/10.1109/9.940942), IEEE Transactions on Automatic Control 46(8), 1318–1321, 2001.
- T.-S. Yoo and S. Lafortune, [“Polynomial-time verification of diagnosability of partially observed discrete-event systems”](https://doi.org/10.1109/TAC.2002.802763), IEEE Transactions on Automatic Control 47(9), 1491–1495, 2002.
- W. Qiu and R. Kumar, “Decentralized Failure Diagnosis of Discrete Event Systems”, IEEE Transactions on Automatic Control 51, 2006.
- S. Genc and S. Lafortune, [“Predictability of event occurrences in partially-observed discrete-event systems”](https://doi.org/10.1016/j.automatica.2008.06.022), Automatica 45(2), 301–311, 2009.
- L. K. Carvalho, J. C. Basilio and M. V. Moreira, [“Robust diagnosis of discrete event systems against intermittent loss of observations”](https://doi.org/10.1016/j.automatica.2012.06.042), Automatica 48(9), 2068–2078, 2012.
- L. K. Carvalho, M. V. Moreira, J. C. Basilio and S. Lafortune, [“Robust diagnosis of discrete-event systems against permanent loss of observations”](https://doi.org/10.1016/j.automatica.2012.09.017), Automatica 49(1), 223–231, 2013.
- L. K. Carvalho, M. V. Moreira and J. C. Basilio, [“Diagnosability of intermittent sensor faults in discrete event systems”](https://doi.org/10.1016/j.automatica.2017.01.017), Automatica 79, 315–325, 2017.
- J. C. Basilio and G. M. O. Silva, [“A Diagnoser-Based Approach to Diagnosis and Diagnosability of Repeated Faults of Discrete-Event Systems”](https://doi.org/10.1109/TAC.2025.3546163), IEEE Transactions on Automatic Control 70(8), 5491–5498, 2025.
- G. M. O. Silva and J. C. Basilio, [“Codiagnosability of Repeated Faults of Discrete Event Systems”](https://doi.org/10.1109/TCYB.2026.3756888), IEEE Transactions on Cybernetics, 2026.
- R. J. Barcelos and J. C. Basilio, [“Disjunctive fault prediction of decentralized discrete event systems: Verification, predictor design and K-copredictability”](https://doi.org/10.1016/j.automatica.2022.110769), Automatica 148, 110769, 2023.
- S. Miao, P. Jancar, J. Komenda, T. Masopust, A. Lai and Y. Ji, [“Weak Prognosability of Discrete Event Systems”](https://doi.org/10.1109/WODES69290.2026.11598042), WODES 2026, pp. 217-222, doi:10.1109/WODES69290.2026.11598042.
- S. Hu, S. Miao, J. Komenda and Z. Li, [“Active prognosis and diagnosis of modular discrete-event systems”](https://arxiv.org/abs/2512.10684), arXiv:2512.10684, 2025.

### State estimation and detection delay

- S. Shu, F. Lin and H. Ying, [“Detectability of Discrete Event Systems”](https://doi.org/10.1109/TAC.2007.910713), IEEE Transactions on Automatic Control 52(12), 2356–2359, 2007.
- S. Shu and F. Lin, [“Generalized detectability for discrete event systems”](https://doi.org/10.1016/j.sysconle.2011.02.001), Systems & Control Letters 60(5), 310–317, 2011.
- S. Shu and F. Lin, [“Delayed Detectability of Discrete Event Systems”](https://doi.org/10.1109/TAC.2012.2224255), IEEE Transactions on Automatic Control 58(4), 862–875, 2013.

## Cyber-Attacks and Resilient Control

[Cyber-Attacks and Resilient Control](Cyber-Attacks-and-Resilient-Control)

- L. K. Carvalho, Y.-C. Wu, R. Kwong and S. Lafortune, ["Detection and mitigation of classes of attacks in supervisory control systems"](https://doi.org/10.1016/j.automatica.2018.07.017), Automatica 97, 121–133, 2018.
- P. M. Lima, M. V. S. Alves, L. K. Carvalho and M. V. Moreira, ["Security of Cyber-Physical Systems: Design of a Security Supervisor to Thwart Attacks"](https://doi.org/10.1109/TASE.2021.3076697), IEEE Transactions on Automation Science and Engineering 19(3), 2030–2041, 2022.
- P. M. Lima, L. K. Carvalho and M. V. Moreira, ["Detectable and Undetectable Network Attack Security of Cyber-physical Systems"](https://doi.org/10.1016/j.ifacol.2018.06.298), IFAC-PapersOnLine 51(7), 179–185, 2018.
- F. Lin, R. Tai and R. Su, ["Attack Synthesis in Supervisory Control of Discrete Event Systems"](https://doi.org/10.1109/WODES69290.2026.11598314), WODES 2026, 319–324. Related work on ALTER attack languages.
- F. Wang, J. Komenda and F. Lin, ["Coordination Control of Discrete Event Systems under Cyber Attacks"](https://arxiv.org/abs/2309.11965), arXiv:2309.11965, 2023/2026. Related work on coordination control with local supervisors.

## Automata theory, bisimulation, learning, and derivatives

[Automata Modeling](Automata-Modeling) · [Automata Operations and Equivalences](Automata-Operations-and-Equivalences) · [Regular Expressions and Automata Learning](Regular-Expressions-and-Automata-Learning) · [Completely Reachable and Synchronizing Automata](Completely-Reachable-and-Synchronizing-Automata) · [Common Interfaces, Pipe Operators, and Conversions](Common-Interfaces-Pipe-Operators-and-Conversions)

### Finite automata, minimization, and synchronization

- J. E. Hopcroft, R. Motwani and J. D. Ullman, *Introduction to Automata Theory, Languages, and Computation*, 2nd ed., Addison-Wesley, 2001.
- E. F. Moore, [“Gedanken-experiments on sequential machines”](https://doi.org/10.1515/9781400882618-006), in Automata Studies (Annals of Mathematics Studies 34), Princeton University Press, 129–154, 1956.
- J. Hopcroft, [“An n log n algorithm for minimizing states in a finite automaton”](https://doi.org/10.1016/B978-0-12-417750-5.50022-1), in Theory of Machines and Computations, Academic Press, 189–196, 1971.
- A. Valmari, [“Fast brief practical DFA minimization”](https://doi.org/10.1016/j.ipl.2011.12.004), Information Processing Letters 112(6), 213–217, 2012.
- J. Černý, “A Note on Homogeneous Experiments with Finite Automata” (translated title), Mathematical and Physical Journal of the Slovak Academy of Sciences 14(3), 208–216, 1964.
- D. Eppstein, [“Reset Sequences for Monotonic Automata”](https://doi.org/10.1137/0219033), SIAM Journal on Computing 19(3), 500–510, 1990.
- M. V. Volkov, [“Synchronizing Automata and the Cerny Conjecture”](https://doi.org/10.1007/978-3-540-88282-4_4), LATA 2008, LNCS 5196, 11–27, 2008.
- M. De Wulf, L. Doyen, T. A. Henzinger and J.-F. Raskin, “Antichains: A New Algorithm for Checking Universality of Finite Automata”, Computer Aided Verification (CAV), 2006.
- F. Bonchi and D. Pous, “Checking NFA Equivalence with Bisimulations up to Congruence”, ACM Symposium on Principles of Programming Languages (POPL), 2013.

### Graphs, simulation, and bisimulation

- R. E. Tarjan, [“Depth-First Search and Linear Graph Algorithms”](https://doi.org/10.1137/0201010), SIAM Journal on Computing 1(2), 146–160, 1972.
- R. Paige and R. E. Tarjan, [“Three Partition Refinement Algorithms”](https://doi.org/10.1137/0216062), SIAM Journal on Computing 16(6), 973–989, 1987.
- P. C. Kanellakis and S. A. Smolka, [“CCS expressions, finite state processes, and three problems of equivalence”](https://doi.org/10.1016/0890-5401(90)90025-D), Information and Computation 86(1), 43–68, 1990.
- J.-C. Fernandez, [“An implementation of an efficient algorithm for bisimulation equivalence”](https://doi.org/10.1016/0167-6423(90)90071-K), Science of Computer Programming 13(2-3), 219–236, 1990.
- R. Milner, [“A Calculus of Communicating Systems”](https://doi.org/10.1007/3-540-10235-3), LNCS 92, Springer, 1980.
- R. Milner, *Communication and Concurrency*, Prentice Hall, 1989.
- R. Milner, “An Algebraic Definition of Simulation between Programs”, International Joint Conference on Artificial Intelligence (IJCAI), 1971.
- M. R. Henzinger, T. A. Henzinger and P. W. Kopke, “Computing Simulations on Finite and Infinite Graphs”, IEEE Symposium on Foundations of Computer Science (FOCS), 1995.
- J. F. Groote and F. W. Vaandrager, “An Efficient Algorithm for Branching Bisimulation and Stuttering Equivalence”, International Colloquium on Automata, Languages and Programming (ICALP), 1990.
- R. J. van Glabbeek and W. P. Weijland, “Branching Time and Abstraction in Bisimulation Semantics”, Journal of the ACM 43, 1996.

### Infinite words and Büchi acceptance

- J. R. Büchi, “On a Decision Method in Restricted Second Order Arithmetic”, *Logic, Methodology and Philosophy of Science*, Stanford University Press, 1962.
- Y. Choueka, “Theories of Automata on ω-Tapes: A Simplified Approach”, Journal of Computer and System Sciences 8, 1974.
- C. Courcoubetis, M. Vardi, P. Wolper and M. Yannakakis, “Memory-Efficient Algorithms for the Verification of Temporal Properties”, Formal Methods in System Design 1, 1992.

### Regular expressions and derivatives

- V. M. Glushkov, “The Abstract Theory of Automata”, Russian Mathematical Surveys 16, 1961.
- J. A. Brzozowski, [“Derivatives of Regular Expressions”](https://doi.org/10.1145/321239.321249), Journal of the ACM 11(4), 481–494, 1964.
- K. Thompson, [“Programming Techniques: Regular expression search algorithm”](https://doi.org/10.1145/363347.363387), Communications of the ACM 11(6), 419–422, 1968.
- G. Berry and R. Sethi, “From Regular Expressions to Deterministic Automata”, Theoretical Computer Science 48, 1986.
- V. M. Antimirov, “Partial Derivatives of Regular Expressions and Finite Automaton Constructions”, Theoretical Computer Science 155, 1996.

### Active learning

- D. Angluin, “Learning Regular Sets from Queries and Counterexamples”, Information and Computation 75, 1987.
- R. L. Rivest and R. E. Schapire, “Inference of Finite Automata Using Homing Sequences”, Information and Computation 103, 1993.
- M. Isberner, F. Howar and B. Steffen, “The TTT Algorithm: A Redundancy-Free Approach to Active Automata Learning”, Runtime Verification (RV), 2014.

## Symbolic BDD synthesis

[Symbolic BDD Synthesis](Symbolic-BDD-Synthesis) · [Symbolic Supervisor Reduction](Symbolic-Supervisor-Reduction) · [Supervisory Control](Supervisory-Control) · [CIF Models](CIF-Models)

### Decision diagrams, saturation, and variable ordering

- R. E. Bryant, [“Graph-Based Algorithms for Boolean Function Manipulation”](https://doi.org/10.1109/TC.1986.1676819), IEEE Transactions on Computers C-35(8), 677–691, 1986.
- O. Coudert and J. C. Madre, [“A Unified Framework for the Formal Verification of Sequential Circuits”](https://doi.org/10.1109/ICCAD.1990.129859), Proceedings of the IEEE International Conference on Computer-Aided Design (ICCAD), 126–129, 1990.
- G. Ciardo, G. Lüttgen and R. Siminiceanu, [“Saturation: An Efficient Iteration Strategy for Symbolic State-Space Generation”](https://doi.org/10.1007/3-540-45319-9_23), TACAS 2001, LNCS 2031, 328–342.
- G. Ciardo, R. Marmorstein and R. Siminiceanu, “The Saturation Algorithm for Symbolic State-Space Exploration”, International Journal on Software Tools for Technology Transfer 8, 2006.
- E. Cuthill and J. McKee, “Reducing the Bandwidth of Sparse Symmetric Matrices”, ACM National Conference, 1969.
- S. W. Sloan, [“An Algorithm for Profile and Wavefront Reduction of Sparse Matrices”](https://doi.org/10.1002/nme.1620230208), International Journal for Numerical Methods in Engineering 23, 1986.
- S. W. Sloan, [“A FORTRAN program for profile and wavefront reduction”](https://doi.org/10.1002/nme.1620281111), International Journal for Numerical Methods in Engineering 28(11), 2651–2679, 1989.

### Synthesis and guard reduction

- S. B. Thuijsman, D. Hendriks and M. A. Reniers, [“Reducing the computational effort of symbolic supervisor synthesis”](https://doi.org/10.1007/s10626-024-00403-4), Discrete Event Dynamic Systems 34, 689–732, 2024.
- B. Vahidi, M. Fabian and B. Lennartson, [“Efficient supervisory synthesis of large systems”](https://doi.org/10.1016/j.conengprac.2006.02.013), Control Engineering Practice 14(10), 1157–1167, 2006.
- C. Ma and W. M. Wonham, [“Nonblocking Supervisory Control of State Tree Structures”](https://doi.org/10.1109/TAC.2006.875030), IEEE Transactions on Automatic Control 51(5), 782–793, 2006.
- S. Miremadi, K. Åkesson and B. Lennartson, [“Symbolic Computation of Reduced Guards in Supervisory Control”](https://doi.org/10.1109/TASE.2011.2146249), IEEE Transactions on Automation Science and Engineering 8(4), 754–765, 2011.
- Z. Fei, S. Miremadi, K. Åkesson and B. Lennartson, [“Efficient Symbolic Supervisor Synthesis for Extended Finite Automata”](https://doi.org/10.1109/TCST.2014.2303134), IEEE Transactions on Control Systems Technology 22(6), 2368–2375, 2014.

## Extended finite automata, CIF, and timed DES

[Extended Finite Automata and Timed DES](Extended-Finite-Automata-and-Timed-DES) · [CIF Models](CIF-Models) · [Symbolic BDD Synthesis](Symbolic-BDD-Synthesis)

- M. Sköldstam, K. Åkesson and M. Fabian, [“Modeling of discrete event systems using finite automata with variables”](https://doi.org/10.1109/CDC.2007.4434894), 46th IEEE Conference on Decision and Control (CDC 2007), 3387–3392, 2007.
- S. Miremadi, K. Åkesson and B. Lennartson, [“Extraction and representation of a supervisor using guards in extended finite automata”](https://doi.org/10.1109/WODES.2008.4605944), 9th International Workshop on Discrete Event Systems (WODES 2008), 193–199, 2008.
- L. Ouedraogo, R. Kumar, R. Malik and K. Åkesson, [“Nonblocking and safe control of discrete-event systems modeled as extended finite automata”](https://doi.org/10.1109/TASE.2011.2124457), IEEE Transactions on Automation Science and Engineering 8(3), 560–569, 2011.
- B. A. Brandin and W. M. Wonham, [“Supervisory control of timed discrete-event systems”](https://doi.org/10.1109/9.272327), IEEE Transactions on Automatic Control 39(2), 329–342, 1994.
- D. A. van Beek, W. J. Fokkink, D. Hendriks, A. T. Hofkamp, J. Markovski, J. M. van de Mortel-Fronczak and M. A. Reniers, [“CIF 3: Model-Based Engineering of Supervisory Controllers”](https://doi.org/10.1007/978-3-642-54862-8_48), TACAS 2014, LNCS 8413, 575–580.
- W. J. Fokkink, M. A. Goorden, D. Hendriks, D. A. van Beek, A. T. Hofkamp, F. F. H. Reijnen, P. Etman, L. Moormann, J. M. van de Mortel-Fronczak, M. A. Reniers, J. E. Rooda, B. van der Sanden, R. Schiffelers, S. B. Thuijsman, J. Verbakel and H. Vogel, [“Eclipse ESCET: The Eclipse Supervisory Control Engineering Toolkit”](https://doi.org/10.1007/978-3-031-30820-8_6), TACAS 2023 (Lecture Notes in Computer Science), 44–52.

For language definitions and tooling, see the [Eclipse ESCET CIF documentation](https://eclipse.dev/escet/cif/). The [CIF guide](CIF-Models) describes the subset supported by UltraDES.

## Petri nets: structural and behavioral analysis

[Petri Nets](Petri-Nets) · [Common Interfaces, Pipe Operators, and Conversions](Common-Interfaces-Pipe-Operators-and-Conversions)

### Models, invariants, siphons, and traps

- T. Murata, [“Petri nets: Properties, analysis and applications”](https://doi.org/10.1109/5.24143), Proceedings of the IEEE 77(4), 541–580, 1989.
- J. L. Peterson, *Petri Net Theory and the Modeling of Systems*, Prentice-Hall, 1981.
- J. Desel and J. Esparza, *Free Choice Petri Nets*, Cambridge University Press, 1995.
- J. Martínez and M. Silva, “A Simple and Fast Algorithm to Obtain All Invariants of a Generalised Petri Net”, *Application and Theory of Petri Nets*, Informatik-Fachberichte 52, Springer, 1982.
- J. M. Colom and M. Silva, “Convex Geometry and Semiflows in P/T Nets”, *Advances in Petri Nets 1990*, LNCS 483, Springer, 1991.
- R. Cordone, L. Ferrarini and L. Piroddi, [“Enumeration Algorithms for Minimal Siphons in Petri Nets Based on Place Constraints”](https://doi.org/10.1109/TSMCA.2005.851292), IEEE Transactions on Systems, Man, and Cybernetics, Part A 35(6), 2005.

### Coverability and infinite state spaces

- R. M. Karp and R. E. Miller, [“Parallel program schemata”](https://doi.org/10.1016/S0022-0000(69)80011-5), Journal of Computer and System Sciences 3(2), 147–195, 1969.
- A. Finkel, “The Minimal Coverability Graph for Petri Nets”, *Advances in Petri Nets 1993*, LNCS 674, Springer, 1993.
- P. A. Abdulla, K. Čerāns, B. Jonsson and Y.-K. Tsay, “General Decidability Theorems for Infinite-State Systems”, IEEE Symposium on Logic in Computer Science (LICS), 1996.
- A. Finkel and P. Schnoebelen, “Well-Structured Transition Systems Everywhere!”, Theoretical Computer Science 256, 2001.

### Stubborn sets and unfoldings

- A. Valmari, “Stubborn Sets for Reduced State Space Generation”, *Advances in Petri Nets 1990*, Springer, 1991.
- A. Valmari, [“The State Explosion Problem”](https://doi.org/10.1007/BFb0055044), *Lectures on Petri Nets I: Basic Models*, Springer, 1998.
- K. L. McMillan, “A Technique of State Space Search Based on Unfolding”, Formal Methods in System Design 6, 1995.
- J. Esparza, S. Römer and W. Vogler, “An Improvement of McMillan’s Unfolding Algorithm”, Formal Methods in System Design 20, 2002.

### Inhibitor and reset arcs

- T. Agerwala, “A Complete Model for Representing the Coordination of Asynchronous Processes”, Computer Research Report 32, Johns Hopkins University, 1974.
- C. Dufourd, A. Finkel and P. Schnoebelen, “Reset Nets Between Decidability and Undecidability”, International Colloquium on Automata, Languages and Programming (ICALP), 1998.
- A. Finkel, G. Geeraerts, J.-F. Raskin and L. Van Begin, “On the ω-Language Expressive Power of Extended Petri Nets”, Theoretical Computer Science 356, 2006.

## Petri net supervision and diagnosis

[Petri Nets](Petri-Nets) · [Supervisory Control](Supervisory-Control) · [Observers, Diagnosability, and Detectability](Observer-Diagnosability-and-Detectability)

### Monitor places, admissibility, and deadlock prevention

- K. Yamalidou, J. Moody, M. Lemmon and P. Antsaklis, [“Feedback Control of Petri Nets Based on Place Invariants”](https://doi.org/10.1016/0005-1098(95)00103-4), Automatica 32(1), 1996.
- J. O. Moody and P. J. Antsaklis, *Supervisory Control of Discrete Event Systems Using Petri Nets*, Kluwer Academic Publishers, 1998.
- J. O. Moody and P. J. Antsaklis, [“Petri Net Supervisors for DES with Uncontrollable and Unobservable Transitions”](https://doi.org/10.1109/9.847725), IEEE Transactions on Automatic Control 45(3), 2000.
- M. V. Iordache and P. J. Antsaklis, *Supervisory Control of Concurrent Systems: A Petri Net Structural Approach*, Birkhäuser, 2006.
- J. Ezpeleta, J. M. Colom and J. Martínez, [“A Petri Net Based Deadlock Prevention Policy for Flexible Manufacturing Systems”](https://doi.org/10.1109/70.370500), IEEE Transactions on Robotics and Automation 11(2), 1995.

### Basis markings, fault detection, and verifier nets

- A. Giua, C. Seatzu and D. Corona, “Marking Estimation of Petri Nets with Silent Transitions”, IEEE Transactions on Automatic Control 52(9), 2007.
- M. P. Cabasino, A. Giua and C. Seatzu, [“Fault Detection for Discrete Event Systems Using Petri Nets with Unobservable Transitions”](https://doi.org/10.1016/j.automatica.2010.06.013), Automatica 46(9), 2010.
- M. P. Cabasino, A. Giua, M. Pocci and C. Seatzu, “Discrete Event Diagnosis Using Labeled Petri Nets. An Application to Manufacturing Systems”, Control Engineering Practice 19(9), 2011.
- M. P. Cabasino, A. Giua, S. Lafortune and C. Seatzu, “A New Approach for Diagnosability Analysis of Petri Nets Using Verifier Nets”, IEEE Transactions on Automatic Control 57, 2012.

## Time and stochastic Petri nets (GSPNs)

[Timed and Stochastic Petri Nets](Timed-and-Stochastic-Petri-Nets) · [Petri Nets](Petri-Nets)

### Firing intervals and state classes

- P. Merlin and D. Farber, “Recoverability of Communication Protocols: Implications of a Theoretical Study”, IEEE Transactions on Communications 24(9), 1976.
- B. Berthomieu and M. Diaz, “Modeling and Verification of Time Dependent Systems Using Time Petri Nets”, IEEE Transactions on Software Engineering 17(3), 1991.
- D. L. Dill, “Timing Assumptions and Verification of Finite-State Concurrent Systems”, *Automatic Verification Methods for Finite State Systems*, LNCS 407, Springer, 1989.

### Stochastic firing and vanishing markings

- M. K. Molloy, “Performance Analysis Using Stochastic Petri Nets”, IEEE Transactions on Computers C-31(9), 1982.
- M. Ajmone Marsan, G. Conte and G. Balbo, “A Class of Generalized Stochastic Petri Nets for the Performance Evaluation of Multiprocessor Systems”, ACM Transactions on Computer Systems 2(2), 1984.
- M. Ajmone Marsan, G. Balbo, G. Conte, S. Donatelli and G. Franceschinis, *Modelling with Generalized Stochastic Petri Nets*, Wiley, 1995.

### Markov chains, uniformization, and numerical methods

- A. Jensen, [“Markoff Chains as an Aid in the Study of Markoff Processes”](https://doi.org/10.1080/03461238.1953.10419459), Scandinavian Actuarial Journal, 1953.
- D. Gross and D. R. Miller, “The Randomization Technique as a Modeling Tool and Solution Procedure for Transient Markov Processes”, Operations Research 32(2), 1984.
- B. L. Fox and P. W. Glynn, “Computing Poisson Probabilities”, Communications of the ACM 31(4), 1988.
- W. J. Stewart, *Introduction to the Numerical Solution of Markov Chains*, Princeton University Press, 1994.
- G. H. Golub and C. F. Van Loan, *Matrix Computations*, 4th ed., Johns Hopkins University Press, 2013.

## Max-plus algebra and timed event graphs

[Max-Plus Algebra](Max-Plus-Algebra) · [Timed and Stochastic Petri Nets](Timed-and-Stochastic-Petri-Nets)

### Tropical algebra, residuation, and linear systems

- R. A. Cuninghame-Green, *Minimax Algebra*, Springer, 1979.
- F. Baccelli, G. Cohen, G. J. Olsder and J.-P. Quadrat, *Synchronization and Linearity: An Algebra for Discrete Event Systems*, Wiley, 1992.
- S. Gaubert, [*Theory of Linear Systems over Dioids*](https://www.cmap.polytechnique.fr/~gaubert/papers.html) (translated title), doctoral thesis, Paris School of Mines, 1992.
- B. Heidergott, G. J. Olsder and J. van der Woude, *Max Plus at Work: Modeling and Analysis of Synchronized Systems: A Course on Max-Plus Algebra and Its Applications*, Princeton University Press, 2006.
- P. Butkovič, *Max-linear Systems: Theory and Algorithms*, Springer, 2010.
- G. Cohen, P. Moller, J.-P. Quadrat and M. Viot, “Algebraic Tools for the Performance Evaluation of Discrete Event Systems”, Proceedings of the IEEE 77(1), 1989.

### Cycle means, cycle ratios, and spectral analysis

- E. L. Lawler, *Combinatorial Optimization: Networks and Matroids*, Holt, Rinehart and Winston, 1976.
- R. M. Karp, “A Characterization of the Minimum Cycle Mean in a Digraph”, Discrete Mathematics 23(3), 1978.
- A. Dasdan and R. K. Gupta, “Faster Maximum and Minimum Mean Cycle Algorithms for System-Performance Analysis”, IEEE Transactions on Computer-Aided Design of Integrated Circuits and Systems 17(10), 1998.
- R. A. Howard, *Dynamic Programming and Markov Processes*, MIT Press, 1960.
- J. Cochet-Terrasson, G. Cohen, S. Gaubert, M. Mc Gettrick and J.-P. Quadrat, “Numerical Computation of Spectral Elements in Max-Plus Algebra”, IFAC Conference on System Structure and Control, 1998.
- S. Sergeev, H. Schneider and P. Butkovič, “On Visualization Scaling, Subeigenvectors and Kleene Stars in Max Algebra”, Linear Algebra and its Applications 431, 2009.
- G. Merlet, T. Nowak and S. Sergeev, “Weak CSR Expansions and Transience Bounds in Max-Plus Algebra”, Linear Algebra and its Applications 461, 2014.

### Two-sided equations and tropical assignment

- R. A. Cuninghame-Green and P. Butkovič, [“The Equation A ⊗ x = B ⊗ y over (max, +)”](https://doi.org/10.1016/S0304-3975(02)00228-1), Theoretical Computer Science 293, 2003.
- P. Butkovič and K. Zimmermann, “A Strongly Polynomial Algorithm for Solving Two-Sided Linear Systems in Max-Algebra”, Discrete Applied Mathematics 154, 2006.
- S. Gaubert and S. Sergeev, [“The Level Set Method for the Two-Sided Max-Plus Eigenproblem”](https://doi.org/10.1007/s10626-012-0137-z), Discrete Event Dynamic Systems 23, 2013.
- H. W. Kuhn, “The Hungarian Method for the Assignment Problem”, Naval Research Logistics Quarterly 2, 1955.
- J. Munkres, “Algorithms for the Assignment and Transportation Problems”, Journal of the Society for Industrial and Applied Mathematics 5, 1957.

### Heaps of pieces and timed resource sharing

- G. X. Viennot, “Heaps of Pieces, I: Basic Definitions and Combinatorial Lemmas”, Lecture Notes in Mathematics 1234, Springer, 1986.
- S. Gaubert, [“Performance Evaluation of (max,+) Automata”](https://doi.org/10.1109/9.478227), IEEE Transactions on Automatic Control 40(12), 1995.
- S. Gaubert and J. Mairesse, “Modeling and Analysis of Timed Petri Nets Using Heaps of Pieces”, IEEE Transactions on Automatic Control 44(4), 1999.

### Completely reachable automata, synchronization, and synchronization games

- R. Ferens and M. Szykuła, [“Completely Reachable Automata: A Polynomial Algorithm and Quadratic Upper Bounds”](https://doi.org/10.4230/LIPIcs.ICALP.2023.59), *ICALP 2023*, LIPIcs 261, 59:1–59:17, 2023 (extended version [arXiv:2208.05956](https://arxiv.org/abs/2208.05956)).
- E. A. Bondar and M. V. Volkov, [“Completely Reachable Automata”](https://doi.org/10.1007/978-3-319-41114-9_1), *Descriptional Complexity of Formal Systems (DCFS 2016)*, LNCS 9777, pp. 1–17, 2016.
- D. Eppstein, [“Reset Sequences for Monotonic Automata”](https://doi.org/10.1137/0219033), *SIAM Journal on Computing* 19(3), 500–510, 1990.
- H. Fernau, C. Haase, S. Hoffmann, and M. Volkov, [“Winning Strategies for the Synchronization Game on Subclasses of Finite Automata”](https://arxiv.org/abs/2409.06971), *NCMA 2024*, 2024.
- F. M. Fominykh, P. V. Martyugin, and M. V. Volkov, “P(l)aying for Synchronization”, *International Journal of Foundations of Computer Science* 24(6), 765–780, 2013.

## See Also

[Home](Home) · [Getting Started](Getting-Started) · [Common Interfaces, Pipe Operators, and Conversions](Common-Interfaces-Pipe-Operators-and-Conversions) · [Input, Output, and Visualization](Input-Output-and-Visualization)

