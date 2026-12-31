# Build a local report from the raw XML logs written by StoryLog.
# Only derived combat data enters the HTML, never story, chat or commands.
require 'date'
require 'json'
require 'fileutils'

class CombatDay
  DAMAGE = /\b(\d+) (?:points? of )?damage\b|\b(\d+) hits!/
  ACTIONS = {
    /^You swing\b/ => 'Melee',
    /^You take aim and fire|^Nocking another arrow to your|^Raising your .* bow/ => 'Archery',
    /^You level your .* and call down/ => 'Excoriate',
    /^You launch a quick bash|^You snap your arm forward|^You .*your .*shield at/ => 'Shield attack',
    /^(?:Flowing with deadly grace, you|With fluid motion, you|You (?:bring your|angle your|turn and sweep|rush |rotate your)|With a broad flourish, you|Your blade licks out|Twisting and spinning among your)/ => 'Blade maneuver',
    /^You (?:gesture|channel) at\b/ => 'Spell'
  }
  # The same flare can describe itself differently to other characters.
  FLARES = {
    /resonating song/i => 'Starsong',
    /leaping tongues of holy fire/i => 'Holy fire',
    /unseen daggers/i => 'Shadow daggers',
    /electric light|lightning|electricity|electrified aura|charged light|sparkling tendrils|jagged sparks|crackling energy/i => 'Blessings',
    /spike on your/i => 'Shield spike',
    /black-green glow/i => 'Xazkruvrixis',
    /tumbling current/i => 'Rusalkan',
    /fiery torrent/i => 'Fire',
    /shower of pure water/i => 'Water',
    /burst of plasma/i => 'Plasma',
    /concussive force/i => 'Concussion',
    /spectral shapes/i => 'Spectral charge'
  }
  attr_reader :hits, :actions, :deaths, :players
  def initialize
    @hits, @actions, @deaths, @players = [], [], {}, []
    @names = {}
  end

  def read(file, player)
    @players << player
    @player, @mana, @area, @hp, @dead = player, nil, 'Unknown', {}, {}
    @hands = {}
    # A response ends at a server prompt. Don't guess the time of a partial response.
    buffer = +''
    File.foreach(file, encoding: 'UTF-8') do |line|
      buffer << line.scrub
      buffer.clear if buffer.bytesize > 2_000_000
      next unless line.include?('</prompt>')
      while (prompt = buffer.match(/<prompt\b[^>]*\btime=["'](\d+)["'][^>]*>.*?<\/prompt>/m))
        parse(prompt.pre_match, prompt[1].to_i)
        buffer = prompt.post_match
      end
    end
  end

  def parse(xml, time)
    xml.scan(/<(right|left)\b[^>]*>([^<]*)<\/\1>/) do |hand, item|
      @hands[hand] = item.strip
    end
    if (room = xml.scan(/<streamWindow id=['"]room['"][^>]*subtitle="([^"]+)"/).last)
      @area = room.first.sub(/\A\s*-\s*/, '').sub(/ - \d+\]?\z/, '').delete('[]').split(',').first
    end
    values = xml.scan(/<progressBar\b[^>]*\bid=['"]mana['"][^>]*\btext=['"]mana (\d+)\//i).flatten.map(&:to_i)
    spent = @mana - values.first if @mana && values.size == 1 && values.first < @mana
    @mana = values.last unless values.empty?

    # A creature can be dead with positive HP. Use first death flags, not zero HP.
    changed, fallen = [], []
    xml.scan(/<crtrStatus\b[^>]+>/).each do |tag|
      id = tag[/\bexist=["'](\d+)/, 1]
      hp = tag[/\bhealth=["'](-?\d+)/, 1]
      next unless id && hp
      changed << id if @hp[id] && @hp[id] > hp.to_i
      @hp[id] = hp.to_i
      if tag.match?(/\bdead=["']1/) && !@dead[id]
        @dead[id] = true
        fallen << id
      end
    end
    return unless xml.match?(DAMAGE) || xml.match?(/<castTime|You (?:swing|take aim|gesture|channel)|\bAS: /)

    xml.scan(/<a exist=["'](\d+)["'][^>]*>([^<]+)<\/a>/) do |id, name|
      next unless @hp.key?(id)
      name = name.sub(/'s\z/, '').sub(/\A(?:an?|the) /i, '')
      @names[id] = name if name.length > @names[id].to_s.length
    end
    body = xml.gsub(/<component\b.*?<\/component>|<pushStream\b.*?<popStream[^>]*>|<preset id=['"](?:speech|whisper|thought)['"]>.*?<\/preset>/m, '')
    text = body.gsub(/<[^>]+>/, '')
    spell = text[/\b(?:invoke the phrase for|mystical phrase for|invocation for|invoking) ([A-Z][\w' -]{1,45})\.\.\./, 1] ||
            text[/\byou prepare the ([\w' -]{1,45}) spell\.\.\./i, 1]
    target = nil
    candidates = (changed + fallen).uniq
    target = candidates.first if candidates.one?
    action = flare = nil
    first = @hits.size
    body.each_line do |raw|
      line = raw.gsub(/<[^>]+>/, '').strip
      next if line.empty? || line.start_with?('---', 'You also see', 'Also here:', 'Obvious ') || line.include?('&gt;')
      ids = raw.scan(/<a exist=["'](\d+)["']/).flatten.select { |id| @hp.key?(id) }
      if (kind = ACTIONS.find { |pattern, _| pattern.match?(line) }&.last)
        next if kind == 'Spell' && ids.empty? && candidates.empty?
        unless action
          action = @actions.size
          # Describe only what the client observed, never assume an unreported hand was empty.
          gear = %w[right left].map { |h| @hands.fetch(h, '?') }.join(' / ') unless @hands.empty?
          gear ||= line[/\AYou swing (?:an? |your )?(.{1,90}?) at /, 1]
          @actions << {player: @player, time: time, area: @area || 'Unknown', skill: spell || kind, gear: gear || 'Unreported',
                       mana: xml.include?('<castTime') ? spent : nil}
        end
        flare = nil
      elsif line.match?(/\A\w+ (?:swings|fires|gestures|channels|hurls|weaves) .*?\b(?:at|toward)\b/i) ||
            line.match?(/\b(?:at you!|you (?:take|suffer) \d+ points? of damage)/i)
        action = flare = nil
        next
      end
      next unless action
      target = line.include?('is pinned beneath') ? ids.first : ids.last unless ids.empty?
      flare = nil if line.match?(/ricochets off|\A(?:AS|CS|UAF):|\band hit for |\bstrike again!/)
      if line.start_with?('**')
        # Healing and resource procs alone don't count as damaging flares.
        next if line.match?(/Necrotic energy|Harvested essence|gain succor|tattoo thrums/i)
        flare = [FLARES.find { |pattern, _| pattern.match?(line) }&.last || 'Other flare', @hits.size]
      end
      next unless (m = DAMAGE.match(line))
      amount = (m[1] || m[2]).to_i
      next if amount.zero?
      @hits << {a: action, target: target, damage: amount, flare: flare&.first, proc: flare&.last}
    end

    # Only award a kill if a damage line and the new death flag agree on the ID.
    fallen.each do |id|
      hit = @hits[first..].reverse.find { |h| h[:target] == id }
      next unless hit
      @deaths[id] = hit if !@deaths[id] || @actions[hit[:a]][:time] < @actions[@deaths[id][:a]][:time]
    end
  end

  def data
    @deaths.each_value { |hit| hit[:kill] = true }
    rows = @hits.map { |h| h.merge(foe: @names[h[:target]] || 'Unresolved') }
    {players: @players, actions: @actions, hits: rows}
  end
end

def combat_range(root, from, through)
  raise ArgumentError, 'End date precedes start date.' if through < from
  names = Dir.children(root).sort.select { |n| n.match?(/\A[[:alpha:]'-]+\z/) }
  result = {date: from.iso8601, through: through.iso8601, generated: Time.now.strftime('%H:%M %Z'),
            players: [], actions: [], hits: [], days: []}
  (from..through).each do |date|
    day = CombatDay.new
    names.each do |name|
      file = File.join(root, name, date.strftime('%Y-%m'), "#{date.iso8601} #{name}.xml")
      day.read(file, name) if File.file?(file)
    end
    next if day.players.empty?
    data = day.data
    result[:days] << date.iso8601
    result[:players] |= day.players
    offset, hit_offset = result[:actions].size, result[:hits].size
    data[:actions].each { |a| a[:day] = date.iso8601 }
    data[:hits].each do |h|
      h[:a] += offset
      h[:proc] += hit_offset if h[:proc]
    end
    result[:actions].concat(data[:actions])
    result[:hits].concat(data[:hits])
  end
  result
end

if $PROGRAM_NAME == __FILE__
  open_report = ARGV.delete('--open')
  root, day, last, destination = ARGV
  if !root && Gem.win_platform?
    require 'win32ole'
    root = File.join(WIN32OLE.new('WScript.Shell').SpecialFolders('MyDocuments'), 'Ironmantle Logs')
  end
  abort 'Usage: ruby report.rb "Ironmantle Logs" [YYYY-MM-DD]' unless root
  date = day ? Date.iso8601(day) : Date.today
  through = last ? Date.iso8601(last) : date
  abort 'Choose an end date on or after the start.' if date > through
  abort "No log folder found at #{root}." unless Dir.exist?(root)
  payload = combat_range(root, date, through)
  abort 'No raw XML logs for these dates. Enable XML logging in Game menu > Logging.' if payload[:days].empty?
  abort 'No recognized combat hits in these logs. Try another date range.' if payload[:hits].empty?
  html = File.read(File.join(__dir__, 'dashboard.html'), encoding: 'UTF-8')
  stem = date == through ? date.iso8601 : "#{date.iso8601}_#{through.iso8601}"
  output = destination || File.join(__dir__, 'output', "#{stem}.html")
  FileUtils.mkdir_p(File.dirname(output))
  File.write(output, html.sub('/*REPORT*/null') { JSON.generate(payload).gsub('<') { '\u003c' } }, mode: 'wb')
  puts "#{payload[:days].size} days, #{payload[:players].size} characters, #{payload[:actions].size} actions, #{payload[:hits].size} hits, #{payload[:hits].count { |h| h[:kill] }} kills"
  if open_report && Gem.win_platform?
    require 'win32ole'
    WIN32OLE.new('Shell.Application').ShellExecute(File.expand_path(output).tr('/', '\\'))
  end
end
