# References

Bibliography of the algorithms and concepts that the UltraDES API documentation (XML comments) cites. Every entry was
checked against the Crossref bibliographic records (title, authors, year, venue, volume, pages, DOI) unless it is
marked "no DOI". The XML documentation of each algorithm points to the short form (author and year) of these entries.

## Supervisory control theory (Ramadge-Wonham framework)
- [RW87] P. J. Ramadge and W. M. Wonham, "Supervisory Control of a Class of Discrete Event Processes", SIAM Journal on Control and Optimization 25(1), 206-230, 1987. doi:10.1137/0325013
- [RW89] P. J. G. Ramadge and W. M. Wonham, "The control of discrete event systems", Proceedings of the IEEE 77(1), 81-98, 1989. doi:10.1109/5.21072
- [WR87] W. M. Wonham and P. J. Ramadge, "On the Supremal Controllable Sublanguage of a Given Language", SIAM Journal on Control and Optimization 25(3), 637-659, 1987. doi:10.1137/0325036
- [WR88] W. M. Wonham and P. J. Ramadge, "Modular supervisory control of discrete-event systems", Mathematics of Control, Signals, and Systems 1(1), 13-30, 1988. doi:10.1007/BF02551233
- [CL08] C. G. Cassandras and S. Lafortune, "Introduction to Discrete Event Systems", 2nd ed., Springer, 2008. doi:10.1007/978-0-387-68612-7 (3rd ed., 2021: doi:10.1007/978-3-030-72274-6)
- [WC19] W. M. Wonham and K. Cai, "Supervisory Control of Discrete-Event Systems", Springer (Communications and Control Engineering), 2019. doi:10.1007/978-3-319-77452-7
- [KG95] R. Kumar and V. K. Garg, "Modeling and Control of Logical Discrete Event Systems", Kluwer/Springer, 1995. doi:10.1007/978-1-4615-2217-1
- [QC00] M. H. de Queiroz and J. E. R. Cury, "Modular Supervisory Control of Large Scale Discrete Event Systems", in Discrete Event Systems: Analysis and Control (WODES 2000), Kluwer, 103-110, 2000. doi:10.1007/978-1-4615-4493-7_10  (local modular supervisory control)
- [SW04] R. Su and W. M. Wonham, "Supervisor Reduction for Discrete-Event Systems", Discrete Event Dynamic Systems 14(1), 31-53, 2004. doi:10.1023/B:DISC.0000005009.40749.b6
- [LW88] F. Lin and W. M. Wonham, "On observability of discrete-event systems", Information Sciences 44(3), 173-198, 1988. doi:10.1016/0020-0255(88)90001-1
- [CZW15] K. Cai, R. Zhang and W. M. Wonham, "Relative Observability of Discrete-Event Systems and Its Supremal Sublanguages", IEEE Transactions on Automatic Control 60(3), 659-670, 2015. doi:10.1109/TAC.2014.2341891
- [FW08] L. Feng and W. M. Wonham, "On the Computation of Natural Observers in Discrete-Event Systems", Discrete Event Dynamic Systems 20(1), 63-102, 2010 (online 2008). doi:10.1007/s10626-008-0054-3
- [LW90] F. Lin and W. M. Wonham, "Decentralized control and coordination of discrete-event systems with partial observation", IEEE Transactions on Automatic Control 35(12), 1330-1337, 1990. doi:10.1109/9.61009

## Compositional / modular synthesis and nonblocking verification
- [FM09] H. Flordal and R. Malik, "Compositional Verification in Supervisory Control", SIAM Journal on Control and Optimization 48(3), 1914-1938, 2009. doi:10.1137/070695526
- [MSR06] R. Malik, D. Streader and S. Reeves, "Conflicts and Fair Testing", International Journal of Foundations of Computer Science 17(4), 797-813, 2006. doi:10.1142/S012905410600411X
- [MMF14] S. Mohajerani, R. Malik and M. Fabian, "A Framework for Compositional Synthesis of Modular Nonblocking Supervisors", IEEE Transactions on Automatic Control 59(1), 150-162, 2014. doi:10.1109/TAC.2013.2283109
- [PCL09] P. N. Pena, J. E. R. Cury and S. Lafortune, "Verification of Nonconflict of Supervisors Using Abstractions", IEEE Transactions on Automatic Control 54(12), 2803-2815, 2009. doi:10.1109/TAC.2009.2031730
- [SSR10] R. Su, J. H. van Schuppen and J. E. Rooda, "Aggregative Synthesis of Distributed Supervisors Based on Automaton Abstraction", IEEE Transactions on Automatic Control 55(7), 1627-1640, 2010. doi:10.1109/TAC.2010.2042342

## Symbolic (BDD-based) synthesis, Eclipse ESCET / CIF
- [Bry86] R. E. Bryant, "Graph-Based Algorithms for Boolean Function Manipulation", IEEE Transactions on Computers C-35(8), 677-691, 1986. doi:10.1109/TC.1986.1676819
- [CLS01] G. Ciardo, G. Luettgen and R. Siminiceanu, "Saturation: An Efficient Iteration Strategy for Symbolic State-Space Generation", TACAS 2001, LNCS 2031, 328-342. doi:10.1007/3-540-45319-9_23
- [THR24] S. B. Thuijsman, D. Hendriks and M. A. Reniers, "Reducing the computational effort of symbolic supervisor synthesis", Discrete Event Dynamic Systems 34, 689-732, 2024. doi:10.1007/s10626-024-00403-4  (DSM-based BDD variable ordering: weighted Cuthill-McKee, Sloan, DCSH; Weighted Event Span; Algorithm 1 = symbolic synthesis fixpoint, Algorithm 6 = efficient application of state-exclusion requirements, as used by the UltraDES symbolic and CIF engines)
- [Slo89] S. W. Sloan, "A FORTRAN program for profile and wavefront reduction", International Journal for Numerical Methods in Engineering 28(11), 2651-2679, 1989. doi:10.1002/nme.1620281111  (and S. W. Sloan, "An algorithm for profile and wavefront reduction of sparse matrices", Int. J. Numer. Methods Eng. 23(2), 239-251, 1986. doi:10.1002/nme.1620230208)
- [VFL06] B. Vahidi, M. Fabian and B. Lennartson, "Efficient supervisory synthesis of large systems", Control Engineering Practice 14(10), 1157-1167, 2006. doi:10.1016/j.conengprac.2006.02.013
- [MAL11] S. Miremadi, K. Akesson and B. Lennartson, "Symbolic Computation of Reduced Guards in Supervisory Control", IEEE Transactions on Automation Science and Engineering 8(4), 754-765, 2011. doi:10.1109/TASE.2011.2146249
- [FMAL14] Z. Fei, S. Miremadi, K. Akesson and B. Lennartson, "Efficient Symbolic Supervisor Synthesis for Extended Finite Automata", IEEE Transactions on Control Systems Technology 22(6), 2368-2375, 2014. doi:10.1109/TCST.2014.2303134
- [MW06] C. Ma and W. M. Wonham, "Nonblocking Supervisory Control of State Tree Structures", IEEE Transactions on Automatic Control 51(5), 782-793, 2006. doi:10.1109/TAC.2006.875030
- [CIF14] D. A. van Beek, W. J. Fokkink, D. Hendriks and A. Hofkamp, "CIF 3: Model-Based Engineering of Supervisory Controllers", TACAS 2014, LNCS 8413, 575-580. doi:10.1007/978-3-642-54862-8_48
- [ESCET23] W. J. Fokkink, Y. Goorden, D. Hendriks, D. A. van Beek et al., "Eclipse ESCET: The Eclipse Supervisory Control Engineering Toolkit", TACAS 2023 (Lecture Notes in Computer Science), 44-52. doi:10.1007/978-3-031-30820-8_6
- Eclipse ESCET documentation, "CIF language reference" and "CIF data-based synthesis tool", https://eclipse.dev/escet/cif/ (version 0.9 is the one the UltraDES CIF importer follows).

## Extended finite automata and timed DES
- [SAF07] M. Skoldstam, K. Akesson and M. Fabian, "Modeling of discrete event systems using finite automata with variables", 46th IEEE Conference on Decision and Control (CDC 2007), 3387-3392, 2007. doi:10.1109/CDC.2007.4434894
- [MAL08] S. Miremadi, K. Akesson and B. Lennartson, "Extraction and representation of a supervisor using guards in extended finite automata", 9th International Workshop on Discrete Event Systems (WODES 2008), 193-199, 2008. doi:10.1109/WODES.2008.4605944
- [OKMA11] L. Ouedraogo, R. Kumar, R. Malik and K. Akesson, "Nonblocking and safe control of discrete-event systems modeled as extended finite automata", IEEE Transactions on Automation Science and Engineering 8(3), 560-569, 2011. doi:10.1109/TASE.2011.2124457
- [BW94] B. A. Brandin and W. M. Wonham, "Supervisory control of timed discrete-event systems", IEEE Transactions on Automatic Control 39(2), 329-342, 1994. doi:10.1109/9.272327

## Observation: opacity, diagnosability, detectability, observers
- [SHJ07] A. Saboori and C. N. Hadjicostis, "Notions of security and opacity in discrete event systems", 46th IEEE CDC, 5056-5061, 2007. doi:10.1109/CDC.2007.4434515
- [SH11] A. Saboori and C. N. Hadjicostis, "Verification of K-Step Opacity and Analysis of Its Complexity", IEEE Transactions on Automation Science and Engineering 8(3), 549-559, 2011. doi:10.1109/TASE.2011.2106775
- [SH12] A. Saboori and C. N. Hadjicostis, "Verification of Infinite-Step Opacity and Complexity Considerations", IEEE Transactions on Automatic Control 57(5), 1265-1269, 2012. doi:10.1109/TAC.2011.2173774
- [SH13] A. Saboori and C. N. Hadjicostis, "Verification of initial-state opacity in security applications of discrete event systems", Information Sciences 246, 115-132, 2013. doi:10.1016/j.ins.2013.05.033
- [Lin11] F. Lin, "Opacity of discrete event systems and its applications", Automatica 47(3), 496-503, 2011. doi:10.1016/j.automatica.2011.01.002
- [WL13] Y.-C. Wu and S. Lafortune, "Comparative analysis of related notions of opacity in centralized and coordinated architectures", Discrete Event Dynamic Systems 23(3), 307-339, 2013. doi:10.1007/s10626-012-0145-z
- [SSL95] M. Sampath, R. Sengupta, S. Lafortune, K. Sinnamohideen and D. Teneketzis, "Diagnosability of discrete-event systems", IEEE Transactions on Automatic Control 40(9), 1555-1575, 1995. doi:10.1109/9.412626
- [JHCK01] S. Jiang, Z. Huang, V. Chandra and R. Kumar, "A polynomial algorithm for testing diagnosability of discrete-event systems", IEEE Transactions on Automatic Control 46(8), 1318-1321, 2001. doi:10.1109/9.940942
- [YL02] T.-S. Yoo and S. Lafortune, "Polynomial-time verification of diagnosability of partially observed discrete-event systems", IEEE Transactions on Automatic Control 47(9), 1491-1495, 2002. doi:10.1109/TAC.2002.802763
- [SLY07] S. Shu, F. Lin and H. Ying, "Detectability of Discrete Event Systems", IEEE Transactions on Automatic Control 52(12), 2356-2359, 2007. doi:10.1109/TAC.2007.910713
- [SL11] S. Shu and F. Lin, "Generalized detectability for discrete event systems", Systems & Control Letters 60(5), 310-317, 2011. doi:10.1016/j.sysconle.2011.02.001
- [GL09] S. Genc and S. Lafortune, "Predictability of event occurrences in partially-observed discrete-event systems", Automatica 45(2), 301-311, 2009. doi:10.1016/j.automatica.2008.06.022

## Automata, graphs, bisimulation, Petri nets, regular expressions
- [Hop71] J. Hopcroft, "An n log n algorithm for minimizing states in a finite automaton", in Theory of Machines and Computations, Academic Press, 189-196, 1971. doi:10.1016/B978-0-12-417750-5.50022-1
- [Val12] A. Valmari, "Fast brief practical DFA minimization", Information Processing Letters 112(6), 213-217, 2012. doi:10.1016/j.ipl.2011.12.004
- [Moo56] E. F. Moore, "Gedanken-experiments on sequential machines", in Automata Studies (Annals of Mathematics Studies 34), Princeton University Press, 129-154, 1956. doi:10.1515/9781400882618-006
- [PT87] R. Paige and R. E. Tarjan, "Three Partition Refinement Algorithms", SIAM Journal on Computing 16(6), 973-989, 1987. doi:10.1137/0216062
- [KS90] P. C. Kanellakis and S. A. Smolka, "CCS expressions, finite state processes, and three problems of equivalence", Information and Computation 86(1), 43-68, 1990. doi:10.1016/0890-5401(90)90025-D
- [Fer90] J.-C. Fernandez, "An implementation of an efficient algorithm for bisimulation equivalence", Science of Computer Programming 13(2-3), 219-236, 1990. doi:10.1016/0167-6423(90)90071-K
- [Mil80] R. Milner, "A Calculus of Communicating Systems", LNCS 92, Springer, 1980. doi:10.1007/3-540-10235-3  (observation equivalence / weak bisimulation; see also R. Milner, "Communication and Concurrency", Prentice Hall, 1989)
- [Tar72] R. E. Tarjan, "Depth-First Search and Linear Graph Algorithms", SIAM Journal on Computing 1(2), 146-160, 1972. doi:10.1137/0201010
- [Cer64] J. Cerny, "Poznamka k homogennym experimentom s konecnymi automatmi" (A note on homogeneous experiments with finite automata), Matematicko-fyzikalny casopis Slovenskej akademie vied 14(3), 208-216, 1964. no DOI (printed reference)
- [Epp90] D. Eppstein, "Reset Sequences for Monotonic Automata", SIAM Journal on Computing 19(3), 500-510, 1990. doi:10.1137/0219033
- [Vol08] M. V. Volkov, "Synchronizing Automata and the Cerny Conjecture", LATA 2008, LNCS 5196, 11-27, 2008. doi:10.1007/978-3-540-88282-4_4
- [Mur89] T. Murata, "Petri nets: Properties, analysis and applications", Proceedings of the IEEE 77(4), 541-580, 1989. doi:10.1109/5.24143
- [KM69] R. M. Karp and R. E. Miller, "Parallel program schemata", Journal of Computer and System Sciences 3(2), 147-195, 1969. doi:10.1016/S0022-0000(69)80011-5
- [Bz64] J. A. Brzozowski, "Derivatives of Regular Expressions", Journal of the ACM 11(4), 481-494, 1964. doi:10.1145/321239.321249
- [Tho68] K. Thompson, "Programming Techniques: Regular expression search algorithm", Communications of the ACM 11(6), 419-422, 1968. doi:10.1145/363347.363387
- [HMU01] J. E. Hopcroft, R. Motwani and J. D. Ullman, "Introduction to Automata Theory, Languages, and Computation", 2nd/3rd ed., Addison-Wesley/Pearson (2001/2006). no DOI
