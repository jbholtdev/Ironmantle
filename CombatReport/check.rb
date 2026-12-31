require_relative 'report'
require 'tmpdir'

Dir.mktmpdir do |root|
  file = File.join(root, 'sample.xml')
  File.write(file, <<~XML)
    <right exist="99">blue sword</right><left>Empty</left>
    <progressBar id='mana' text='mana 90/100'/>
    <crtrStatus exist="11" health="52"/><crtrStatus exist="12" health="60"/>
    <prompt time="100">&gt;</prompt>
    <a exist="-2">Bob</a> swings a sword at a <a exist="11">troll</a>!
    ... and hits for 30 points of damage!
    <prompt time="101">&gt;</prompt>
    <progressBar id='mana' text='mana 72/100'/><castTime value='105'/>
    <crtrStatus exist="11" health="2" dead="1"/><crtrStatus exist="12" health="18"/>
    You intone a phrase of elemental power while raising your hands, invoking Cone of Elements...
    You gesture at a <a exist="11">troll</a>.
    ... and hit for 20 points of damage!
    You weave twin beams of fire and water at a <a exist="12">goblin</a>!
    ... and hit for 30 points of damage!
    ** Your weapon bursts alight with leaping tongues of holy fire! **
    ... 10 points of damage!
    ... 2 points of damage!
    <prompt time="102">&gt;</prompt>
    <crtrStatus exist="11" health="2" dead="1"/>
    You swing a sword at a <a exist="11">troll</a>!
    ... and hit for 6 points of damage!
    <prompt time="110">&gt;</prompt>
    You swing again!
    ... 100 points of damage!
  XML
  day = CombatDay.new
  day.read(file, 'Ann')
  rows = day.data[:hits]
  raise 'Observer or unfinished response counted' unless rows.map { |h| h[:damage] } == [20, 30, 10, 2, 6]
  raise 'Wrong creature' unless rows.map { |h| h[:foe] } == %w[troll goblin goblin goblin troll]
  raise 'Wrong kill' unless rows.select { |h| h[:kill] } == [rows.first]
  raise 'Wrong mana' unless day.actions.map { |a| a[:mana] } == [18, nil]
  raise 'Split cast' unless rows.first(4).map { |h| h[:a] }.uniq == [0] && day.actions[0][:skill] == 'Cone of Elements'
  raise 'Split flare' unless rows.select { |h| h[:flare] }.map { |h| h[:proc] } == [2, 2]
  raise 'Held gear not carried to attack' unless day.actions.all? { |a| a[:gear] == 'blue sword / Empty' }
  first = Date.new(2026, 12, 31)
  [first, first.next_day].each do |date|
    month = File.join(root, 'Ann', date.strftime('%Y-%m'))
    FileUtils.mkdir_p(month)
    FileUtils.cp(file, File.join(month, "#{date.iso8601} Ann.xml"))
  end
  combined = combat_range(root, first.prev_day, first.next_day)
  raise 'Wrong day coverage' unless combined[:days] == %w[2026-12-31 2027-01-01] && combined[:players] == ['Ann']
  raise 'Lost action references' unless combined[:hits].map { |h| h[:a] }.uniq == [0, 1, 2, 3]
  raise 'Collapsed distinct flares' unless combined[:hits].filter_map { |h| h[:proc] }.uniq == [2, 7]
  raise 'Collapsed kills on different days' unless combined[:hits].count { |h| h[:kill] } == 2
  puts 'Combat report parser and date range checks passed.'
end
